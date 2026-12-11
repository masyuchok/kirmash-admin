using backend.Data;
using backend.Models;
using backend.Services.Auth;
using backend.Services.Odoo;
using backend.Services.Shopify;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace backend.Services;

/// <summary>
/// Book transfers between Bukinistka and Kirma from Kirma supply documents
/// for the Bukinistka supplier (not commercial offers / assignments).
/// </summary>
public sealed class BukinistkaSupplyService
{
    private readonly AppDbContext _db;
    private readonly IConfiguration _config;
    private readonly ShopifyProductCatalogService _shopifyCatalog;
    private readonly OdooPosSalesReader _odooPosSales;
    private readonly ILogger<BukinistkaSupplyService> _logger;

    public BukinistkaSupplyService(
        AppDbContext db,
        IConfiguration config,
        ShopifyProductCatalogService shopifyCatalog,
        OdooPosSalesReader odooPosSales,
        ILogger<BukinistkaSupplyService> logger )
    {
        _db = db;
        _config = config;
        _shopifyCatalog = shopifyCatalog;
        _odooPosSales = odooPosSales;
        _logger = logger;
    }

    public async Task<BukinistkaSupplyListResponse> ListAsync(
        HttpRequest httpRequest,
        CancellationToken cancellationToken = default )
    {
        EnsureBukinistkaSession( httpRequest );

        List<int> configuredSupplierIds = ParseConfiguredSupplierIds();
        IQueryable<Supply> suppliesQuery = _db.Supplies
            .AsNoTracking()
            .Include( s => s.Supplier )
            .Include( s => s.SupplyProducts );
        if (configuredSupplierIds.Count > 0)
        {
            suppliesQuery = suppliesQuery.Where( s =>
                configuredSupplierIds.Contains( s.SupplierId ) );
        }
        else
        {
            // EF-translatable name filter (custom C# helpers are not translated).
            suppliesQuery = suppliesQuery.Where( s =>
                s.Supplier.Name.ToLower().Contains( "букін" )
                || s.Supplier.Name.ToLower().Contains( "bukin" ) );
        }

        List<Supply> kirmaSupplies = await suppliesQuery
            .OrderByDescending( s => s.Date )
            .ThenByDescending( s => s.Id )
            .ToListAsync( cancellationToken );

        List<WorkingLine> working = new();
        foreach (Supply supply in kirmaSupplies)
        {
            foreach (SupplyProduct line in supply.SupplyProducts
                         .OrderBy( p => p.Id ))
            {
                if (line.Quantity == 0)
                {
                    continue;
                }

                bool toKirma = line.Quantity > 0;
                working.Add( new WorkingLine
                {
                    Item = new BukinistkaSupplyListItem
                    {
                        Id = $"supply-{supply.Id}-{line.Id}",
                        SupplyId = supply.Id,
                        SupplyLineId = line.Id,
                        Direction = toKirma ? "ToKirma" : "FromKirma",
                        Source = "kirmaSupply",
                        OccurredAtUtc = supply.Date
                            .ToDateTime( TimeOnly.MinValue, DateTimeKind.Utc )
                            .ToString( "O" ),
                        ProductName = (line.ProductTitle ?? string.Empty).Trim(),
                        ProductAuthor = (line.ProductAuthor ?? string.Empty).Trim(),
                        MainImageUrl = null,
                        Quantity = Math.Abs( line.Quantity ),
                        UnitCost = line.SupplierPrice > 0 ? line.SupplierPrice : null,
                        Note = toKirma
                            ? $"Пастаўка #{supply.Id} у Кірмаш"
                            : $"Вяртанне #{supply.Id} ад Кірмаша"
                    },
                    SupplyId = supply.Id,
                    SupplyLineId = line.Id,
                    SupplyDate = supply.Date,
                    ShopifyProductId = line.ShopifyProductId,
                    HasStoredTitle = !string.IsNullOrWhiteSpace( line.ProductTitle ),
                    IsFromKirma = !toKirma,
                } );
            }
        }

        await ResolveMissingProductTitlesAsync( working, cancellationToken );
        await AttachOdooProductIdsAsync( working, cancellationToken );
        await AttachSoldAndUnpaidAsync( working, cancellationToken );

        List<BukinistkaSupplyListItem> items = working
            .Select( w => w.Item )
            .OrderByDescending( x => x.OccurredAtUtc )
            .ThenByDescending( x => x.Id, StringComparer.OrdinalIgnoreCase )
            .ToList();

        return new BukinistkaSupplyListResponse { Items = items };
    }

    /// <summary>
    /// Creates a FromKirma supply document (negative qty lines) for local accounting only.
    /// No Odoo / Shopify inventory changes.
    /// </summary>
    public async Task<BukinistkaSupplyCreateResponse> CreateFromKirmaAsync(
        HttpRequest httpRequest,
        BukinistkaSupplyCreateRequest request,
        CancellationToken cancellationToken = default )
    {
        EnsureBukinistkaSession( httpRequest );

        if (request.Date == default)
        {
            throw new InvalidOperationException( "Укажыце дату пастаўкі." );
        }

        List<BukinistkaSupplyCreateLine> lines = (request.Products ?? [])
            .Where( p => p != null )
            .ToList();
        if (lines.Count == 0)
        {
            throw new InvalidOperationException( "Дадайце хаця б адзін тавар." );
        }

        HashSet<int> seenOdooIds = new();
        foreach (BukinistkaSupplyCreateLine line in lines)
        {
            if (line.OdooProductId <= 0)
            {
                throw new InvalidOperationException( "Некарэктны ідэнтыфікатар тавара Odoo." );
            }

            if (!seenOdooIds.Add( line.OdooProductId ))
            {
                throw new InvalidOperationException(
                    "Кожны тавар можна дадаць толькі адзін раз." );
            }

            if (line.Quantity <= 0)
            {
                throw new InvalidOperationException(
                    "Колькасць павінна быць большай за 0." );
            }

            if (line.UnitCost < 0)
            {
                throw new InvalidOperationException( "Кошт не можа быць адмоўным." );
            }

            if (string.IsNullOrWhiteSpace( line.ProductName ))
            {
                throw new InvalidOperationException( "У тавара павінна быць назва." );
            }
        }

        int supplierId = await ResolveBukinistkaSupplierIdAsync( cancellationToken );

        await using var tx = await _db.Database.BeginTransactionAsync( cancellationToken );

        Supply supply = new()
        {
            SupplierId = supplierId,
            Date = request.Date,
        };
        _db.Supplies.Add( supply );
        await _db.SaveChangesAsync( cancellationToken );

        foreach (BukinistkaSupplyCreateLine line in lines)
        {
            // Always key by Odoo id so POS sold/unpaid matching stays reliable.
            string productKey = $"odoo:{line.OdooProductId}";
            supply.SupplyProducts.Add( new SupplyProduct
            {
                ShopifyProductId = productKey,
                ShopifyVariantId = string.Empty,
                ProductTitle = line.ProductName.Trim(),
                ProductAuthor = (line.ProductAuthor ?? string.Empty).Trim(),
                // Negative = FromKirma (transfer from Kirma to Buk).
                Quantity = -Math.Abs( line.Quantity ),
                SupplierPrice = line.UnitCost,
                VatRatePercent = 5m,
                MarginPercent = 0m,
                SalePrice = 0m,
                SyncWithShopify = false,
                IsReturnFinalized = true,
            } );
        }

        await _db.SaveChangesAsync( cancellationToken );
        await tx.CommitAsync( cancellationToken );

        return new BukinistkaSupplyCreateResponse { SupplyId = supply.Id };
    }

    public async Task UpdateDateAsync(
        HttpRequest httpRequest,
        int supplyId,
        BukinistkaSupplyUpdateDateRequest request,
        CancellationToken cancellationToken = default )
    {
        EnsureBukinistkaSession( httpRequest );

        if (request.Date == default)
        {
            throw new InvalidOperationException( "Укажыце дату пастаўкі." );
        }

        Supply supply = await LoadOwnedSupplyAsync( supplyId, cancellationToken );
        supply.Date = request.Date;
        await _db.SaveChangesAsync( cancellationToken );
    }

    /// <summary>
    /// Updates absolute quantity on a line (local DB only). Keeps FromKirma/ToKirma sign.
    /// </summary>
    public async Task UpdateLineQuantityAsync(
        HttpRequest httpRequest,
        int supplyLineId,
        BukinistkaSupplyUpdateQuantityRequest request,
        CancellationToken cancellationToken = default )
    {
        EnsureBukinistkaSession( httpRequest );

        if (request.Quantity <= 0)
        {
            throw new InvalidOperationException(
                "Колькасць павінна быць большай за 0." );
        }

        SupplyProduct? line = await _db.SupplyProducts
            .Include( p => p.Supply )
            .FirstOrDefaultAsync( p => p.Id == supplyLineId, cancellationToken );
        if (line is null)
        {
            throw new InvalidOperationException( "Радок пастаўкі не знойдзены." );
        }

        await EnsureOwnedSupplierAsync( line.Supply.SupplierId, cancellationToken );

        int sign = line.Quantity < 0 ? -1 : 1;
        if (line.Quantity == 0)
        {
            // Prefer FromKirma (negative) for Buk accounting lines keyed by odoo:.
            sign = line.ShopifyProductId.StartsWith(
                "odoo:",
                StringComparison.OrdinalIgnoreCase )
                ? -1
                : 1;
        }

        line.Quantity = sign * Math.Abs( request.Quantity );
        await _db.SaveChangesAsync( cancellationToken );
    }

    /// <summary>
    /// Deletes one supply line (local DB only). Removes the supply header when no lines remain.
    /// </summary>
    public async Task DeleteLineAsync(
        HttpRequest httpRequest,
        int supplyLineId,
        CancellationToken cancellationToken = default )
    {
        EnsureBukinistkaSession( httpRequest );

        SupplyProduct? line = await _db.SupplyProducts
            .Include( p => p.Supply )
            .FirstOrDefaultAsync( p => p.Id == supplyLineId, cancellationToken );
        if (line is null)
        {
            throw new InvalidOperationException( "Радок пастаўкі не знойдзены." );
        }

        await EnsureOwnedSupplierAsync( line.Supply.SupplierId, cancellationToken );

        int supplyId = line.SupplyId;
        _db.SupplyProducts.Remove( line );
        await _db.SaveChangesAsync( cancellationToken );

        bool hasRemaining = await _db.SupplyProducts
            .AsNoTracking()
            .AnyAsync( p => p.SupplyId == supplyId, cancellationToken );
        if (!hasRemaining)
        {
            Supply? supply = await _db.Supplies
                .FirstOrDefaultAsync( s => s.Id == supplyId, cancellationToken );
            if (supply is not null)
            {
                _db.Supplies.Remove( supply );
                await _db.SaveChangesAsync( cancellationToken );
            }
        }
    }

    private async Task<Supply> LoadOwnedSupplyAsync(
        int supplyId,
        CancellationToken cancellationToken )
    {
        Supply? supply = await _db.Supplies
            .Include( s => s.Supplier )
            .FirstOrDefaultAsync( s => s.Id == supplyId, cancellationToken );
        if (supply is null)
        {
            throw new InvalidOperationException( "Пастаўка не знойдзена." );
        }

        await EnsureOwnedSupplierAsync( supply.SupplierId, cancellationToken );
        return supply;
    }

    private async Task EnsureOwnedSupplierAsync(
        int supplierId,
        CancellationToken cancellationToken )
    {
        List<int> configured = ParseConfiguredSupplierIds();
        if (configured.Count > 0)
        {
            if (!configured.Contains( supplierId ))
            {
                throw new InvalidOperationException(
                    "Нельга змяняць пастаўку іншага пастаўшчыка." );
            }

            return;
        }

        Supplier? supplier = await _db.Suppliers
            .AsNoTracking()
            .FirstOrDefaultAsync( s => s.Id == supplierId, cancellationToken );
        string name = (supplier?.Name ?? string.Empty).ToLowerInvariant();
        if (!name.Contains( "букін", StringComparison.Ordinal )
            && !name.Contains( "bukin", StringComparison.Ordinal ))
        {
            throw new InvalidOperationException(
                "Нельга змяняць пастаўку іншага пастаўшчыка." );
        }
    }

    private async Task ResolveMissingProductTitlesAsync(
        List<WorkingLine> working,
        CancellationToken cancellationToken )
    {
        List<WorkingLine> missing = working
            .Where( w => string.IsNullOrWhiteSpace( w.Item.ProductName ) )
            .ToList();
        if (missing.Count == 0)
        {
            return;
        }

        HashSet<string> neededIds = missing
            .Select( w => ShopifyIds.NormalizeProductId( w.ShopifyProductId ) )
            .Where( id =>
                !string.IsNullOrWhiteSpace( id )
                && !id.StartsWith( "odoo:", StringComparison.OrdinalIgnoreCase ) )
            .ToHashSet( StringComparer.OrdinalIgnoreCase );

        Dictionary<string, string> titles = new( StringComparer.OrdinalIgnoreCase );

        if (neededIds.Count > 0)
        {
            List<KirmaBukinistkaOffer> offers = await _db.KirmaBukinistkaOffers
                .AsNoTracking()
                .Where( x => x.ProductName != "" && x.ShopifyProductId != "" )
                .OrderByDescending( x => x.Id )
                .ToListAsync( cancellationToken );
            foreach (KirmaBukinistkaOffer offer in offers)
            {
                string key = ShopifyIds.NormalizeProductId( offer.ShopifyProductId );
                if (string.IsNullOrWhiteSpace( key )
                    || !neededIds.Contains( key )
                    || titles.ContainsKey( key ))
                {
                    continue;
                }

                titles[key] = offer.ProductName.Trim();
            }

            void MergeLocalTitle( string productId, string? title )
            {
                string key = ShopifyIds.NormalizeProductId( productId );
                if (string.IsNullOrWhiteSpace( key )
                    || !neededIds.Contains( key )
                    || titles.ContainsKey( key )
                    || string.IsNullOrWhiteSpace( title ))
                {
                    return;
                }

                titles[key] = title.Trim();
            }

            if (neededIds.Any( id => !titles.ContainsKey( id ) ))
            {
                List<VatReportExpenseProduct> expenseProducts = await _db.VatReportExpenseProducts
                    .AsNoTracking()
                    .Where( p => p.ProductTitle != "" )
                    .ToListAsync( cancellationToken );
                foreach (VatReportExpenseProduct product in expenseProducts)
                {
                    MergeLocalTitle( product.ShopifyProductId, product.ProductTitle );
                }
            }

            if (neededIds.Any( id => !titles.ContainsKey( id ) ))
            {
                List<VatReportCashSale> cashSales = await _db.VatReportCashSales
                    .AsNoTracking()
                    .Where( s => s.ProductTitle != "" )
                    .ToListAsync( cancellationToken );
                foreach (VatReportCashSale sale in cashSales)
                {
                    MergeLocalTitle( sale.ShopifyProductId, sale.ProductTitle );
                }
            }

            if (neededIds.Any( id => !titles.ContainsKey( id ) ))
            {
                List<VatReportRowItem> rowItems = await _db.VatReportRowItems
                    .AsNoTracking()
                    .Where( i => i.ProductTitle != "" )
                    .ToListAsync( cancellationToken );
                foreach (VatReportRowItem item in rowItems)
                {
                    MergeLocalTitle( item.ShopifyProductId, item.ProductTitle );
                }
            }

            if (neededIds.Any( id => !titles.ContainsKey( id ) ))
            {
                List<KirmaBukinistkaPosSale> posSales = await _db.KirmaBukinistkaPosSales
                    .AsNoTracking()
                    .Where( s => s.ProductName != "" )
                    .OrderByDescending( s => s.Id )
                    .ToListAsync( cancellationToken );
                foreach (KirmaBukinistkaPosSale sale in posSales)
                {
                    MergeLocalTitle( sale.ShopifyProductId, sale.ProductName );
                }
            }

            List<string> stillMissing = neededIds
                .Where( id => !titles.ContainsKey( id ) )
                .ToList();
            if (stillMissing.Count > 0)
            {
                string shop = (_config["Shopify:Shop"] ?? string.Empty).Trim();
                string accessToken = (_config["Shopify:AccessToken"] ?? string.Empty).Trim();
                if (!string.IsNullOrWhiteSpace( shop ) && !string.IsNullOrWhiteSpace( accessToken ))
                {
                    try
                    {
                        Dictionary<string, string> fromShopify =
                            await _shopifyCatalog.FetchProductTitlesByIdsAsync(
                                shop,
                                accessToken,
                                stillMissing );
                        foreach ((string productId, string title) in fromShopify)
                        {
                            MergeLocalTitle( productId, title );
                        }
                    }
                    catch
                    {
                        // Titles still fall back to ids if Shopify is unavailable.
                    }
                }
            }
        }

        List<(int LineId, string Title)> backfill = new();
        foreach (WorkingLine row in missing)
        {
            string key = ShopifyIds.NormalizeProductId( row.ShopifyProductId );
            if (!string.IsNullOrWhiteSpace( key )
                && titles.TryGetValue( key, out string? title )
                && !string.IsNullOrWhiteSpace( title ))
            {
                row.Item.ProductName = title;
                if (!row.HasStoredTitle)
                {
                    backfill.Add( (row.SupplyLineId, title) );
                }
            }
            else if (string.IsNullOrWhiteSpace( row.Item.ProductName ))
            {
                row.Item.ProductName = string.IsNullOrWhiteSpace( key )
                    ? row.ShopifyProductId
                    : key;
            }
        }

        if (backfill.Count == 0)
        {
            return;
        }

        HashSet<int> lineIds = backfill.Select( x => x.LineId ).ToHashSet();
        List<SupplyProduct> lines = await _db.SupplyProducts
            .Where( p => lineIds.Contains( p.Id ) && p.ProductTitle == "" )
            .ToListAsync( cancellationToken );
        Dictionary<int, string> titleByLine = backfill
            .GroupBy( x => x.LineId )
            .ToDictionary( g => g.Key, g => g.First().Title );
        foreach (SupplyProduct line in lines)
        {
            if (titleByLine.TryGetValue( line.Id, out string? title ))
            {
                line.ProductTitle = title;
            }
        }

        if (lines.Count > 0)
        {
            await _db.SaveChangesAsync( cancellationToken );
        }
    }

    private async Task AttachOdooProductIdsAsync(
        List<WorkingLine> working,
        CancellationToken cancellationToken )
    {
        List<WorkingLine> needLookup = working
            .Where( w => w.IsFromKirma && TryParseOdooProductId( w.ShopifyProductId ) is null )
            .ToList();

        if (needLookup.Count == 0)
        {
            foreach (WorkingLine row in working)
            {
                row.OdooProductId = TryParseOdooProductId( row.ShopifyProductId );
            }

            return;
        }

        HashSet<string> shopifyIds = needLookup
            .Select( w => Shopify.ShopifyIds.NormalizeProductId( w.ShopifyProductId ) )
            .Where( id => !string.IsNullOrWhiteSpace( id ) )
            .ToHashSet( StringComparer.OrdinalIgnoreCase );

        Dictionary<string, int> odooByShopify = new( StringComparer.OrdinalIgnoreCase );
        if (shopifyIds.Count > 0)
        {
            List<KirmaBukinistkaOffer> offers = await _db.KirmaBukinistkaOffers
                .AsNoTracking()
                .Where( x =>
                    x.OdooProductId != null
                    && x.OdooProductId > 0
                    && x.ShopifyProductId != "" )
                .OrderByDescending( x => x.Id )
                .ToListAsync( cancellationToken );

            foreach (KirmaBukinistkaOffer offer in offers)
            {
                string key = Shopify.ShopifyIds.NormalizeProductId( offer.ShopifyProductId );
                if (string.IsNullOrWhiteSpace( key )
                    || !shopifyIds.Contains( key )
                    || odooByShopify.ContainsKey( key ))
                {
                    continue;
                }

                odooByShopify[key] = offer.OdooProductId!.Value;
            }
        }

        foreach (WorkingLine row in working)
        {
            int? parsed = TryParseOdooProductId( row.ShopifyProductId );
            if (parsed is int odooId)
            {
                row.OdooProductId = odooId;
                continue;
            }

            string normalized = Shopify.ShopifyIds.NormalizeProductId( row.ShopifyProductId );
            if (!string.IsNullOrWhiteSpace( normalized )
                && odooByShopify.TryGetValue( normalized, out int mapped ))
            {
                row.OdooProductId = mapped;
            }
        }
    }

    private async Task AttachSoldAndUnpaidAsync(
        List<WorkingLine> working,
        CancellationToken cancellationToken )
    {
        List<WorkingLine> fromKirma = working
            .Where( w => w.IsFromKirma && w.OdooProductId is > 0 )
            .ToList();
        if (fromKirma.Count == 0)
        {
            return;
        }

        HashSet<int> productIds = fromKirma
            .Select( w => w.OdooProductId!.Value )
            .ToHashSet();

        DateOnly earliest = fromKirma.Min( w => w.SupplyDate );
        DateTime sinceUtc = earliest.ToDateTime( TimeOnly.MinValue, DateTimeKind.Utc );

        // Prefer live Odoo POS (and WH/POS moves): local KirmaBukinistkaPosSales only
        // records sales that match offers/own-buffer, so accounting FromKirma lines
        // would otherwise stay at sold=0 even when Odoo shows a sale.
        List<SaleEvent> sales = await LoadSoldEventsAsync(
            productIds,
            sinceUtc,
            cancellationToken );
        if (sales.Count == 0)
        {
            return;
        }

        Dictionary<int, List<WorkingLine>> linesByProduct = fromKirma
            .GroupBy( w => w.OdooProductId!.Value )
            .ToDictionary(
                g => g.Key,
                g => g
                    .OrderBy( w => w.SupplyDate )
                    .ThenBy( w => w.SupplyId )
                    .ThenBy( w => w.SupplyLineId )
                    .ToList() );

        Dictionary<string, int> remainingByLine = fromKirma.ToDictionary(
            w => w.Item.Id,
            w => w.Item.Quantity );

        foreach (SaleEvent sale in sales)
        {
            if (!linesByProduct.TryGetValue( sale.OdooProductId, out List<WorkingLine>? lines ))
            {
                continue;
            }

            DateOnly saleDate = DateOnly.FromDateTime( sale.SoldAtUtc.ToUniversalTime() );
            int need = sale.Quantity;
            foreach (WorkingLine line in lines)
            {
                if (need <= 0)
                {
                    break;
                }

                if (line.SupplyDate > saleDate)
                {
                    continue;
                }

                int remaining = remainingByLine[line.Item.Id];
                if (remaining <= 0)
                {
                    continue;
                }

                int take = Math.Min( need, remaining );
                line.Item.SoldQty += take;
                remainingByLine[line.Item.Id] = remaining - take;
                need -= take;
            }
        }

        foreach (WorkingLine line in fromKirma)
        {
            // Payment-to-Kirma not wired yet (same as Bukinistka inventory).
            line.Item.PaidQty = 0;
            line.Item.QuantityToPay = Math.Max( 0, line.Item.SoldQty - line.Item.PaidQty );
            decimal unit = line.Item.UnitCost ?? 0m;
            line.Item.UnpaidAmount = line.Item.QuantityToPay * unit;
        }
    }

    private async Task<List<SaleEvent>> LoadSoldEventsAsync(
        HashSet<int> productIds,
        DateTime sinceUtc,
        CancellationToken cancellationToken )
    {
        if (_odooPosSales.IsConfigured)
        {
            try
            {
                List<OdooPosSalesReader.PosOrderLine> paid =
                    await _odooPosSales.FetchPaidLinesSinceAsync(
                        sinceUtc,
                        minOrderIdExclusive: null,
                        cancellationToken );
                List<OdooPosSalesReader.PosOrderLine> returns =
                    await _odooPosSales.FetchReturnLinesSinceAsync(
                        sinceUtc,
                        minOrderIdExclusive: null,
                        cancellationToken );

                Dictionary<int, int> netByProduct = new();
                Dictionary<int, DateTime> firstSoldAt = new();
                foreach (OdooPosSalesReader.PosOrderLine line in paid
                             .Where( x => productIds.Contains( x.ProductId ) )
                             .OrderBy( x => x.SoldAtUtc )
                             .ThenBy( x => x.LineId ))
                {
                    int qty = (int)Math.Round( line.Quantity, MidpointRounding.AwayFromZero );
                    if (qty <= 0)
                    {
                        continue;
                    }

                    netByProduct[line.ProductId] =
                        netByProduct.GetValueOrDefault( line.ProductId ) + qty;
                    if (!firstSoldAt.ContainsKey( line.ProductId ))
                    {
                        firstSoldAt[line.ProductId] = line.SoldAtUtc;
                    }
                }

                foreach (OdooPosSalesReader.PosOrderLine line in returns
                             .Where( x => productIds.Contains( x.ProductId ) ))
                {
                    int qty = (int)Math.Round(
                        Math.Abs( line.Quantity ),
                        MidpointRounding.AwayFromZero );
                    if (qty <= 0)
                    {
                        continue;
                    }

                    netByProduct[line.ProductId] =
                        netByProduct.GetValueOrDefault( line.ProductId ) - qty;
                }

                return netByProduct
                    .Where( kv => kv.Value > 0 )
                    .Select( kv => new SaleEvent(
                        kv.Key,
                        kv.Value,
                        firstSoldAt.GetValueOrDefault( kv.Key, sinceUtc ) ) )
                    .OrderBy( x => x.SoldAtUtc )
                    .ThenBy( x => x.OdooProductId )
                    .ToList();
            }
            catch (Exception ex)
            {
                _logger.LogWarning(
                    ex,
                    "Odoo POS sales unavailable for Bukinistka supplies; falling back to local sales." );
            }
        }

        // Fallback: local synced rows, including IsOwnStock (still a sale after FromKirma receipt).
        List<KirmaBukinistkaPosSale> local = await _db.KirmaBukinistkaPosSales
            .AsNoTracking()
            .Where( x =>
                productIds.Contains( x.OdooProductId )
                && !x.IsReversed
                && !x.IsReturn
                && x.Quantity > 0
                && x.SoldAtUtc >= sinceUtc )
            .OrderBy( x => x.SoldAtUtc )
            .ThenBy( x => x.Id )
            .ToListAsync( cancellationToken );

        return local
            .Select( x => new SaleEvent( x.OdooProductId, x.Quantity, x.SoldAtUtc ) )
            .ToList();
    }

    private readonly record struct SaleEvent( int OdooProductId, int Quantity, DateTime SoldAtUtc );

    private static int? TryParseOdooProductId( string productKey )
    {
        if (string.IsNullOrWhiteSpace( productKey ))
        {
            return null;
        }

        string trimmed = productKey.Trim();
        if (trimmed.StartsWith( "odoo:", StringComparison.OrdinalIgnoreCase ))
        {
            string raw = trimmed["odoo:".Length..];
            return int.TryParse( raw, out int id ) && id > 0 ? id : null;
        }

        return null;
    }

    private void EnsureBukinistkaSession( HttpRequest httpRequest )
    {
        if (BukinistkaJwtAuthentication.TryValidateCookie( httpRequest, _config ) is null)
        {
            throw new UnauthorizedAccessException( "Няма актыўнай сесіі Bukinistka." );
        }
    }

    private async Task<int> ResolveBukinistkaSupplierIdAsync(
        CancellationToken cancellationToken )
    {
        List<int> configured = ParseConfiguredSupplierIds();
        if (configured.Count > 0)
        {
            int preferred = configured[0];
            bool exists = await _db.Suppliers
                .AsNoTracking()
                .AnyAsync( s => s.Id == preferred, cancellationToken );
            if (!exists)
            {
                throw new InvalidOperationException(
                    $"Пастаўшчык Букіністка (id={preferred}) не знойдзены." );
            }

            return preferred;
        }

        Supplier? byName = await _db.Suppliers
            .AsNoTracking()
            .Where( s =>
                s.Name.ToLower().Contains( "букін" )
                || s.Name.ToLower().Contains( "bukin" ) )
            .OrderBy( s => s.Id )
            .FirstOrDefaultAsync( cancellationToken );

        if (byName?.Id is not int supplierId || supplierId <= 0)
        {
            throw new InvalidOperationException(
                "Пастаўшчык Букіністка не знойдзены. Дадайце яго ў Кірмашы або наладзьце Bukinistka:KirmaSupplierIds." );
        }

        return supplierId;
    }

    private List<int> ParseConfiguredSupplierIds()
    {
        string? raw = _config["Bukinistka:KirmaSupplierIds"];
        if (string.IsNullOrWhiteSpace( raw ))
        {
            return [];
        }

        return raw
            .Split( ',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries )
            .Select( part => int.TryParse( part, out int id ) ? id : 0 )
            .Where( id => id > 0 )
            .Distinct()
            .ToList();
    }

    private sealed class WorkingLine
    {
        public required BukinistkaSupplyListItem Item { get; init; }
        public int SupplyId { get; init; }
        public int SupplyLineId { get; init; }
        public DateOnly SupplyDate { get; init; }
        public string ShopifyProductId { get; init; } = string.Empty;
        public bool HasStoredTitle { get; init; }
        public bool IsFromKirma { get; init; }
        public int? OdooProductId { get; set; }
    }
}
