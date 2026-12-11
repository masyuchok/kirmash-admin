using backend.Data;
using backend.Models;
using backend.Services.Auth;
using backend.Services.Shopify;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace backend.Services;

public sealed class ConsignmentTransferService
{
    public const string SyncOrderIdPrefix = "consign-";

    private readonly AppDbContext _db;
    private readonly ShopifyInventoryService _shopifyInventory;
    private readonly BukinistkaShopifyOdooDeliverySyncService _odooDeliverySync;
    private readonly IHttpContextAccessor _httpContextAccessor;
    private readonly IConfiguration _config;

    public ConsignmentTransferService(
        AppDbContext db,
        ShopifyInventoryService shopifyInventory,
        BukinistkaShopifyOdooDeliverySyncService odooDeliverySync,
        IHttpContextAccessor httpContextAccessor,
        IConfiguration config )
    {
        _db = db;
        _shopifyInventory = shopifyInventory;
        _odooDeliverySync = odooDeliverySync;
        _httpContextAccessor = httpContextAccessor;
        _config = config;
    }

    public async Task<List<ConsignmentTransferListItemDto>> ListAsync(
        CancellationToken cancellationToken = default )
    {
        List<ConsignmentTransfer> rows = await _db.ConsignmentTransfers
            .AsNoTracking()
            .Include( x => x.Seller )
            .Include( x => x.Lines )
            .OrderByDescending( x => x.TransferredAtUtc )
            .ThenByDescending( x => x.Id )
            .ToListAsync( cancellationToken );

        return rows.Select( x => new ConsignmentTransferListItemDto
        {
            Id = x.Id,
            SellerId = x.SellerId,
            SellerName = x.Seller.CompanyName,
            SellerCountryCode = x.Seller.CountryCode,
            TransferredAtUtc = x.TransferredAtUtc,
            DecreaseStock = x.DecreaseStock,
            Note = x.Note,
            TotalQuantity = x.Lines.Sum( l => l.Quantity ),
            RemainingQuantity = x.Lines.Sum( l => l.RemainingQuantity ),
            LineCount = x.Lines.Count,
        } ).ToList();
    }

    public async Task<ConsignmentTransferDetailsDto> GetAsync(
        int id,
        CancellationToken cancellationToken = default )
    {
        ConsignmentTransfer? transfer = await _db.ConsignmentTransfers
            .AsNoTracking()
            .Include( x => x.Seller )
            .Include( x => x.Lines )
            .FirstOrDefaultAsync( x => x.Id == id, cancellationToken );
        if (transfer is null)
        {
            throw new InvalidOperationException( "Перадача не знойдзена." );
        }

        HashSet<int> lineIds = transfer.Lines.Select( l => l.Id ).ToHashSet();
        List<ConsignmentInvoice> invoices = lineIds.Count == 0
            ? []
            : await _db.ConsignmentInvoices
                .AsNoTracking()
                .Include( x => x.Lines )
                .Where( x => x.Lines.Any( l => lineIds.Contains( l.TransferLineId ) ) )
                .OrderByDescending( x => x.InvoiceDateUtc )
                .ThenByDescending( x => x.Id )
                .ToListAsync( cancellationToken );

        return ToDetailsDto( transfer, invoices );
    }

    public async Task<ConsignmentTransferDetailsDto> CreateAsync(
        ConsignmentTransferCreateRequest request,
        CancellationToken cancellationToken = default )
    {
        if (request.SellerId <= 0)
        {
            throw new InvalidOperationException( "Выберыце прадаўца." );
        }

        ConsignmentSeller? seller = await _db.ConsignmentSellers
            .AsNoTracking()
            .FirstOrDefaultAsync( x => x.Id == request.SellerId, cancellationToken );
        if (seller is null)
        {
            throw new InvalidOperationException( "Прадавец не знойдзены." );
        }

        if (request.TransferredAtUtc == default)
        {
            throw new InvalidOperationException( "Дата перадачы абавязковая." );
        }

        List<ConsignmentTransferLineCreateRequest> lines = (request.Lines ?? [])
            .Where( l => !string.IsNullOrWhiteSpace( l.ShopifyProductId ) && l.Quantity > 0 )
            .ToList();
        if (lines.Count == 0)
        {
            throw new InvalidOperationException( "Дадайце хаця б адзін тавар." );
        }

        foreach (ConsignmentTransferLineCreateRequest line in lines)
        {
            if (line.UnitPrice < 0m)
            {
                throw new InvalidOperationException( "Цана не можа быць адмоўнай." );
            }
        }

        DateTime now = DateTime.UtcNow;
        DateTime transferredAt = DateTime.SpecifyKind( request.TransferredAtUtc, DateTimeKind.Utc );
        ConsignmentTransfer transfer = new()
        {
            SellerId = request.SellerId,
            TransferredAtUtc = transferredAt,
            DecreaseStock = request.DecreaseStock,
            Note = string.IsNullOrWhiteSpace( request.Note ) ? null : request.Note.Trim(),
            CreatedAtUtc = now,
            Lines = lines.Select( l =>
            {
                string productId = ShopifyIds.NormalizeProductId( l.ShopifyProductId.Trim() );
                string variantId = string.IsNullOrWhiteSpace( l.ShopifyVariantId )
                    ? string.Empty
                    : ShopifyIds.NormalizeVariantId( l.ShopifyVariantId.Trim() );
                return new ConsignmentTransferLine
                {
                    ShopifyProductId = productId,
                    ShopifyVariantId = variantId,
                    ProductName = string.IsNullOrWhiteSpace( l.ProductName )
                        ? productId
                        : l.ProductName.Trim(),
                    Quantity = l.Quantity,
                    UnitPrice = Math.Round( l.UnitPrice, 2, MidpointRounding.AwayFromZero ),
                    RemainingQuantity = l.Quantity,
                };
            } ).ToList(),
        };

        _db.ConsignmentTransfers.Add( transfer );
        await _db.SaveChangesAsync( cancellationToken );

        if (transfer.DecreaseStock)
        {
            try
            {
                await ApplyStockDecreaseAsync( transfer, cancellationToken );
            }
            catch
            {
                _db.ConsignmentTransfers.Remove( transfer );
                await _db.SaveChangesAsync( cancellationToken );
                throw;
            }
        }

        return await GetAsync( transfer.Id, cancellationToken );
    }

    private async Task ApplyStockDecreaseAsync(
        ConsignmentTransfer transfer,
        CancellationToken cancellationToken )
    {
        ShopifySession session = ResolveShopifySession();
        Dictionary<string, int> deductByProduct = new( StringComparer.OrdinalIgnoreCase );
        List<(string ProductId, string VariantId, int Quantity)> saleLines = new();

        foreach (ConsignmentTransferLine line in transfer.Lines)
        {
            if (line.Quantity <= 0)
            {
                continue;
            }

            deductByProduct[line.ShopifyProductId] =
                deductByProduct.GetValueOrDefault( line.ShopifyProductId ) - line.Quantity;
            saleLines.Add( (line.ShopifyProductId, line.ShopifyVariantId, line.Quantity) );
        }

        string syncOrderId = $"{SyncOrderIdPrefix}{transfer.Id}";
        string note = $"Рэалізацыя #{transfer.Id}";

        try
        {
            if (deductByProduct.Count > 0)
            {
                await _shopifyInventory.ApplyInventoryDeltasByProductKeyAsync(
                    session.Shop,
                    session.AccessToken,
                    deductByProduct );
            }

            // Buk→Kirma SyncOnSale only: «наша продажа» у Букіністкі (Wydanie + DeliverySync).
            // Do not touch Kirma→Buk consignment stock at Buk for an external reseller transfer.
            await _odooDeliverySync.CreateForManualSaleOrderAsync(
                syncOrderId,
                note,
                transfer.TransferredAtUtc,
                saleLines,
                cancellationToken,
                onlyDirection: KirmaBukinistkaOfferDirections.BukinistkaToKirma );
        }
        catch
        {
            if (deductByProduct.Count > 0)
            {
                Dictionary<string, int> restore = deductByProduct.ToDictionary(
                    kv => kv.Key,
                    kv => -kv.Value,
                    StringComparer.OrdinalIgnoreCase );
                try
                {
                    await _shopifyInventory.ApplyInventoryDeltasByProductKeyAsync(
                        session.Shop,
                        session.AccessToken,
                        restore );
                }
                catch
                {
                    // Best-effort restore; original exception is rethrown below.
                }
            }

            try
            {
                await _odooDeliverySync.CancelForManualSaleOrderAsync( syncOrderId, cancellationToken );
            }
            catch
            {
                // Best-effort cancel.
            }

            throw;
        }
    }

    private ShopifySession ResolveShopifySession()
    {
        if (ShopifySessionReader.TryGet( _httpContextAccessor, out ShopifySession session ))
        {
            return session;
        }

        string shop = (_config["Shopify:Shop"] ?? string.Empty).Trim();
        string accessToken = (_config["Shopify:AccessToken"] ?? string.Empty).Trim();
        if (!string.IsNullOrWhiteSpace( shop ) && !string.IsNullOrWhiteSpace( accessToken ))
        {
            return new ShopifySession( shop, accessToken );
        }

        throw new InvalidOperationException(
            "Няма Shopify-кантэксту для абнаўлення склада (сесія або Shopify:Shop/AccessToken)." );
    }

    private static ConsignmentTransferDetailsDto ToDetailsDto(
        ConsignmentTransfer transfer,
        List<ConsignmentInvoice> invoices ) =>
        new()
        {
            Id = transfer.Id,
            SellerId = transfer.SellerId,
            Seller = ConsignmentSellerService.ToDto( transfer.Seller ),
            TransferredAtUtc = transfer.TransferredAtUtc,
            DecreaseStock = transfer.DecreaseStock,
            Note = transfer.Note,
            CreatedAtUtc = transfer.CreatedAtUtc,
            Lines = transfer.Lines
                .OrderBy( l => l.Id )
                .Select( l => new ConsignmentTransferLineDto
                {
                    Id = l.Id,
                    ShopifyProductId = l.ShopifyProductId,
                    ShopifyVariantId = l.ShopifyVariantId,
                    ProductName = l.ProductName,
                    Quantity = l.Quantity,
                    UnitPrice = l.UnitPrice,
                    RemainingQuantity = l.RemainingQuantity,
                    OdooProductId = l.OdooProductId,
                } )
                .ToList(),
            Invoices = invoices.Select( inv => new ConsignmentInvoiceSummaryDto
            {
                Id = inv.Id,
                InvoiceNumber = inv.InvoiceNumber,
                InvoiceDateUtc = inv.InvoiceDateUtc,
                VatReportId = inv.VatReportId,
                VatReportRowId = inv.VatReportRowId,
                TotalQuantity = inv.Lines.Sum( l => l.Quantity ),
                GrossAmount = inv.Lines.Sum( l =>
                    Math.Round( l.UnitPrice * l.Quantity, 2, MidpointRounding.AwayFromZero ) ),
            } ).ToList(),
        };
}
