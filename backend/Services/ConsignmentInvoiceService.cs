using backend.Data;
using backend.Models;
using backend.Services.Shopify;
using Microsoft.EntityFrameworkCore;

namespace backend.Services;

public sealed class ConsignmentInvoiceService
{
    private readonly AppDbContext _db;
    private readonly VatReportGenerationService _generation;
    private readonly VatReportMutationService _mutations;
    private readonly VatReportLockService _locks;

    public ConsignmentInvoiceService(
        AppDbContext db,
        VatReportGenerationService generation,
        VatReportMutationService mutations,
        VatReportLockService locks )
    {
        _db = db;
        _generation = generation;
        _mutations = mutations;
        _locks = locks;
    }

    public async Task<ConsignmentInvoiceResultDto> CreateInvoiceAsync(
        int transferId,
        ConsignmentInvoiceCreateRequest request,
        CancellationToken cancellationToken = default )
    {
        ConsignmentTransfer? transfer = await _db.ConsignmentTransfers
            .Include( x => x.Seller )
            .Include( x => x.Lines )
            .FirstOrDefaultAsync( x => x.Id == transferId, cancellationToken );
        if (transfer is null)
        {
            throw new InvalidOperationException( "Перадача не знойдзена." );
        }

        if (request.InvoiceDateUtc == default)
        {
            throw new InvalidOperationException( "Дата фактуры абавязковая." );
        }

        string invoiceNumber = (request.InvoiceNumber ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace( invoiceNumber ))
        {
            throw new InvalidOperationException( "Нумар фактуры абавязковы." );
        }

        List<ConsignmentInvoiceLineRequest> reqLines = (request.Lines ?? [])
            .Where( l => l.TransferLineId > 0 && l.Quantity > 0 )
            .ToList();
        if (reqLines.Count == 0)
        {
            throw new InvalidOperationException( "Абярыце хаця б адзін радок для фактуры." );
        }

        Dictionary<int, ConsignmentTransferLine> linesById = transfer.Lines.ToDictionary( l => l.Id );
        List<(ConsignmentTransferLine Line, int Qty, decimal UnitPrice)> allocations = new();
        foreach (ConsignmentInvoiceLineRequest req in reqLines)
        {
            if (!linesById.TryGetValue( req.TransferLineId, out ConsignmentTransferLine? line ))
            {
                throw new InvalidOperationException( $"Радок перадачы #{req.TransferLineId} не знойдзены." );
            }

            if (req.Quantity > line.RemainingQuantity)
            {
                throw new InvalidOperationException(
                    $"Для «{line.ProductName}» засталося {line.RemainingQuantity} шт., абрана {req.Quantity}." );
            }

            if (req.UnitPrice < 0m)
            {
                throw new InvalidOperationException( "Цана не можа быць адмоўнай." );
            }

            allocations.Add( (
                line,
                req.Quantity,
                Math.Round( req.UnitPrice, 2, MidpointRounding.AwayFromZero ) ) );
        }

        DateTime invoiceDateUtc = DateTime.SpecifyKind( request.InvoiceDateUtc, DateTimeKind.Utc );
        int periodYear = invoiceDateUtc.Year;
        int periodMonth = invoiceDateUtc.Month;
        VatReportHelpers.ValidatePeriod( periodYear, periodMonth );

        List<VatReportForeignRowItemCreateRequest> vatItems = allocations
            .Select( a => new VatReportForeignRowItemCreateRequest
            {
                ShopifyProductId = a.Line.ShopifyProductId,
                ShopifyVariantId = a.Line.ShopifyVariantId,
                ProductTitle = a.Line.ProductName,
                Quantity = a.Qty,
                UnitPrice = a.UnitPrice,
            } )
            .ToList();

        bool isPoland = string.Equals(
            transfer.Seller.CountryCode,
            "PL",
            StringComparison.OrdinalIgnoreCase );

        int vatReportId;
        int? vatReportRowId;
        string? shopifyOrderId;
        string reportType;
        decimal grossAmount;
        List<ConsignmentInvoiceLine> invoiceLines = new();

        if (isPoland)
        {
            decimal vatRate = request.VatRatePercent ?? 5m;
            if (vatRate != 5m && vatRate != 23m)
            {
                throw new InvalidOperationException( "Стаўка VAT павінна быць 5 або 23." );
            }

            VatReport report = await GetOrCreatePolandReportAsync( periodYear, periodMonth, cancellationToken );
            VatReportRow row = await _mutations.AddPolandManualRowWithoutStockEffectsAsync(
                report.Id,
                invoiceNumber,
                invoiceDateUtc,
                vatRate,
                vatItems,
                shopifyOrderIdPrefix: "manual-consign-",
                assignmentReason: "consignment-invoice" );

            vatReportId = report.Id;
            vatReportRowId = row.Id;
            shopifyOrderId = row.ShopifyOrderId;
            reportType = VatReportType.Poland;
            grossAmount = row.GrossAmount;

            foreach ((ConsignmentTransferLine line, int qty, decimal unitPrice) in allocations)
            {
                invoiceLines.Add( new ConsignmentInvoiceLine
                {
                    TransferLineId = line.Id,
                    Quantity = qty,
                    UnitPrice = unitPrice,
                    VatRatePercent = vatRate,
                } );
                line.RemainingQuantity -= qty;
            }
        }
        else
        {
            string deliveryAddress = string.Join(
                ", ",
                new[]
                {
                    transfer.Seller.Address,
                    $"{transfer.Seller.PostalCode} {transfer.Seller.City}".Trim(),
                    transfer.Seller.CountryCode
                }.Where( s => !string.IsNullOrWhiteSpace( s ) ) );

            (VatReport report, VatReportRow firstRow, string orderId, decimal gross) =
                await _mutations.AddForeignManualRowWithoutStockEffectsAsync(
                    periodYear,
                    periodMonth,
                    invoiceNumber,
                    invoiceDateUtc,
                    transfer.Seller.CompanyName,
                    deliveryAddress,
                    transfer.Seller.CountryCode,
                    vatItems,
                    shopifyOrderIdPrefix: "manual-consign-" );

            vatReportId = report.Id;
            vatReportRowId = firstRow.Id;
            shopifyOrderId = orderId;
            reportType = VatReportType.Foreign;
            grossAmount = gross;

            Dictionary<string, decimal> rateByProduct = firstRow.Items
                .GroupBy(
                    i => ShopifyIds.NormalizeProductId( i.ShopifyProductId ),
                    StringComparer.OrdinalIgnoreCase )
                .ToDictionary(
                    g => g.Key,
                    g => g.First().AssignedVatRatePercent,
                    StringComparer.OrdinalIgnoreCase );

            foreach ((ConsignmentTransferLine line, int qty, decimal unitPrice) in allocations)
            {
                decimal rate = rateByProduct.TryGetValue( line.ShopifyProductId, out decimal r )
                    ? r
                    : firstRow.VatRatePercent;
                invoiceLines.Add( new ConsignmentInvoiceLine
                {
                    TransferLineId = line.Id,
                    Quantity = qty,
                    UnitPrice = unitPrice,
                    VatRatePercent = rate,
                } );
                line.RemainingQuantity -= qty;
            }
        }

        ConsignmentInvoice invoice = new()
        {
            SellerId = transfer.SellerId,
            InvoiceNumber = invoiceNumber,
            InvoiceDateUtc = invoiceDateUtc,
            VatReportId = vatReportId,
            VatReportRowId = vatReportRowId,
            ShopifyOrderId = shopifyOrderId,
            CreatedAtUtc = DateTime.UtcNow,
            Lines = invoiceLines,
        };
        _db.ConsignmentInvoices.Add( invoice );
        await _db.SaveChangesAsync( cancellationToken );

        return new ConsignmentInvoiceResultDto
        {
            InvoiceId = invoice.Id,
            VatReportId = vatReportId,
            VatReportRowId = vatReportRowId,
            PeriodYear = periodYear,
            PeriodMonth = periodMonth,
            InvoiceNumber = invoiceNumber,
            ReportType = reportType,
            GrossAmount = grossAmount,
        };
    }

    private async Task<VatReport> GetOrCreatePolandReportAsync(
        int periodYear,
        int periodMonth,
        CancellationToken cancellationToken )
    {
        await _locks.EnsurePeriodUnlockedAsync( periodYear, periodMonth );

        VatReport? existing = await _db.VatReports
            .FirstOrDefaultAsync(
                r =>
                    r.PeriodYear == periodYear &&
                    r.PeriodMonth == periodMonth &&
                    r.Type == VatReportType.Poland,
                cancellationToken );

        if (existing is not null)
        {
            return existing;
        }

        await _generation.GenerateAsync( periodYear, periodMonth, VatReportType.Poland );

        VatReport? created = await _db.VatReports
            .FirstOrDefaultAsync(
                r =>
                    r.PeriodYear == periodYear &&
                    r.PeriodMonth == periodMonth &&
                    r.Type == VatReportType.Poland,
                cancellationToken );

        if (created is null)
        {
            throw new InvalidOperationException(
                "Не ўдалося стварыць польскую справаздачу за абраны месяц." );
        }

        return created;
    }
}
