using backend.Data;
using backend.Models;
using backend.Services.Shopify;
using Microsoft.EntityFrameworkCore;

namespace backend.Services;

public class VatReportMutationService
{
    private readonly AppDbContext _db;
    private readonly IHttpContextAccessor _httpContextAccessor;
    private readonly IConfiguration _config;
    private readonly ShopifyInventoryService _shopifyInventory;
    private readonly BukinistkaShopifyOdooDeliverySyncService _odooDeliverySync;
    private readonly VatReportLockService _locks;
    private readonly VatReportFinanceSyncService _financeSync;
    private readonly VatReportGenerationService _generation;

    public VatReportMutationService(
        AppDbContext db,
        IHttpContextAccessor httpContextAccessor,
        IConfiguration config,
        ShopifyInventoryService shopifyInventory,
        BukinistkaShopifyOdooDeliverySyncService odooDeliverySync,
        VatReportLockService locks,
        VatReportFinanceSyncService financeSync,
        VatReportGenerationService generation )
    {
        _db = db;
        _httpContextAccessor = httpContextAccessor;
        _config = config;
        _shopifyInventory = shopifyInventory;
        _odooDeliverySync = odooDeliverySync;
        _locks = locks;
        _financeSync = financeSync;
        _generation = generation;
    }

    public async Task MoveRowToForeignAsync( int rowId, string deliveryName, string deliveryAddress )
        {
            await _locks.EnsurePeriodUnlockedByRowIdAsync( rowId );
            VatReportRow? sourceRow = await _db.VatReportRows
                .Include( r => r.Items )
                .Include( r => r.VatReport )
                .FirstOrDefaultAsync( r => r.Id == rowId );
            if (sourceRow is null)
            {
                throw new InvalidOperationException( "Радок справаздачы не знойдзены." );
            }
            if (!string.Equals( sourceRow.VatReport.Type, VatReportType.Poland, StringComparison.OrdinalIgnoreCase ))
            {
                throw new InvalidOperationException( "Перанос у замежныя даступны толькі з польскага справаздачы." );
            }

            string cleanName = (deliveryName ?? string.Empty).Trim();
            string cleanAddress = (deliveryAddress ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace( cleanName ))
            {
                throw new InvalidOperationException( "Увядзіце імя атрымальніка для фактуры." );
            }
            if (string.IsNullOrWhiteSpace( cleanAddress ))
            {
                throw new InvalidOperationException( "Увядзіце адрас для пераносу ў замежныя." );
            }

            int year = sourceRow.VatReport.PeriodYear;
            int month = sourceRow.VatReport.PeriodMonth;
            VatReport sourceReport = sourceRow.VatReport;

            VatReport? targetReport = await _db.VatReports
                .FirstOrDefaultAsync( r =>
                    r.PeriodYear == year &&
                    r.PeriodMonth == month &&
                    r.Type == VatReportType.Foreign
                );
            if (targetReport is null)
            {
                targetReport = new VatReport
                {
                    PeriodYear = year,
                    PeriodMonth = month,
                    Type = VatReportType.Foreign,
                    Name = VatReportHelpers.BuildReportName( VatReportType.Foreign, year, month ),
                    Document = null,
                    Vat = 0m,
                    VatCredit = 0m,
                    VatToPay = 0m,
                    Documents = [],
                    ShopifyOrderIds = [],
                    CreatedAtUtc = DateTime.UtcNow
                };
                _db.VatReports.Add( targetReport );
                await _db.SaveChangesAsync();
            }

            string safeOrderNumber = (sourceRow.OrderNumber ?? string.Empty).Trim();
            string orderNumberBase = string.IsNullOrWhiteSpace( safeOrderNumber ) ? $"manual-{sourceRow.Id}" : safeOrderNumber;
            string encodedOrderNumber = VatReportHelpers.EncodeOrderNumberWithContact( orderNumberBase, cleanName, cleanAddress );
            string targetShopifyOrderId = !string.IsNullOrWhiteSpace( sourceRow.ShopifyOrderId )
                ? sourceRow.ShopifyOrderId
                : $"manual-moved-{sourceRow.Id}";

            VatReportRow targetRow = new()
            {
                VatReportId = targetReport.Id,
                ShopifyOrderId = targetShopifyOrderId,
                OrderNumber = encodedOrderNumber,
                OrderDateUtc = sourceRow.OrderDateUtc,
                VatRatePercent = sourceRow.VatRatePercent,
                GrossAmount = sourceRow.GrossAmount,
                VatAmount = sourceRow.VatAmount,
                NetAmount = sourceRow.NetAmount,
                ShippingGrossAmount = sourceRow.ShippingGrossAmount,
                ShippingNetAmount = sourceRow.ShippingNetAmount,
                InvoiceFileName = sourceRow.InvoiceFileName,
                InvoiceContentType = sourceRow.InvoiceContentType,
                InvoiceData = sourceRow.InvoiceData,
                Items = sourceRow.Items.Select( i => new VatReportRowItem
                {
                    ShopifyProductId = i.ShopifyProductId,
                    ShopifyVariantId = i.ShopifyVariantId,
                    VariantTitle = i.VariantTitle,
                    ProductTitle = i.ProductTitle,
                    ProductType = i.ProductType,
                    Quantity = i.Quantity,
                    UnitPrice = i.UnitPrice,
                    GrossAmount = i.GrossAmount,
                    AssignedVatRatePercent = i.AssignedVatRatePercent,
                    AssignmentReason = i.AssignmentReason
                } ).ToList()
            };

            _db.VatReportRows.Add( targetRow );
            _db.VatReportRows.Remove( sourceRow );
            await _db.SaveChangesAsync();

            await RecalculateReportTotalsAsync( sourceReport.Id );
            await RecalculateReportTotalsAsync( targetReport.Id );
        }

    public async Task UpdateRowAsync(
            int rowId,
            decimal vatRatePercent,
            decimal grossAmount,
            decimal vatAmount,
            decimal netAmount,
            decimal? shippingGrossAmount = null,
            string? orderNumber = null
        )
        {
            await _locks.EnsurePeriodUnlockedByRowIdAsync( rowId );
            if (vatRatePercent != 0m && vatRatePercent != 5m && vatRatePercent != 23m)
            {
                throw new InvalidOperationException( "Стаўка VAT павінна быць 0, 5 або 23." );
            }
            if (grossAmount < 0m || vatAmount < 0m || netAmount < 0m)
            {
                throw new InvalidOperationException( "Сумы не могуць быць адмоўнымі." );
            }

            VatReportRow? row = await _db.VatReportRows
                .Include( r => r.VatReport )
                .FirstOrDefaultAsync( r => r.Id == rowId );
            if (row is null)
            {
                throw new InvalidOperationException( "Радок справаздачы не знойдзены." );
            }

            row.VatRatePercent = VatReportHelpers.Round2( vatRatePercent );
            row.GrossAmount = VatReportHelpers.Round2( grossAmount );
            row.VatAmount = VatReportHelpers.Round2( vatAmount );
            row.NetAmount = VatReportHelpers.Round2( netAmount );
            if (shippingGrossAmount.HasValue)
            {
                if (shippingGrossAmount.Value < 0m)
                {
                    throw new InvalidOperationException( "Сума дастаўкі не можа быць адмоўнай." );
                }

                row.ShippingGrossAmount = VatReportHelpers.Round2( shippingGrossAmount.Value );
                decimal rate = row.VatRatePercent / 100m;
                row.ShippingNetAmount = VatReportHelpers.Round2( row.ShippingGrossAmount / (1m + rate) );
            }

            if (orderNumber is not null)
            {
                string newBase = orderNumber.Trim();
                if (string.IsNullOrWhiteSpace( newBase ))
                {
                    throw new InvalidOperationException( "Нумар заказа не можа быць пустым." );
                }

                row.OrderNumber = RebuildEncodedOrderNumber( row.OrderNumber, newBase );
            }

            int reportId = row.VatReportId;
            decimal totalVat = await _db.VatReportRows
                .Where( x => x.VatReportId == reportId )
                .Select( x => x.Id == rowId ? row.VatAmount : x.VatAmount )
                .SumAsync();

            VatReport report = row.VatReport;
            report.Vat = VatReportHelpers.Round2( totalVat );
            report.VatToPay = report.Vat;

            await _db.SaveChangesAsync();
            await _financeSync.SyncPeriodForReportIdAsync( reportId );
        }

    public async Task UpdateRowItemVatAsync( int itemId, decimal vatRatePercent )
        {
            await _locks.EnsurePeriodUnlockedByRowItemIdAsync( itemId );
            if (vatRatePercent != 0m && vatRatePercent != 5m && vatRatePercent != 23m)
            {
                throw new InvalidOperationException( "Стаўка VAT павінна быць 0, 5 або 23." );
            }

            VatReportRowItem? item = await _db.VatReportRowItems
                .Include( i => i.VatReportRow )
                .FirstOrDefaultAsync( i => i.Id == itemId );
            if (item is null)
            {
                throw new InvalidOperationException( "Пазіцыя радка справаздачы не знойдзена." );
            }

            VatReportRow row = item.VatReportRow;
            item.AssignedVatRatePercent = VatReportHelpers.Round2( vatRatePercent );
            item.AssignmentReason = "manual override";

            // When items in the same order are assigned to different VAT rates,
            // the delivery (shipping) must be split across those VAT groups too.
            int reportId = row.VatReportId;
            string shopifyOrderId = row.ShopifyOrderId;

            List<VatReportRow> orderRows = await _db.VatReportRows
                .Where( r => r.VatReportId == reportId && r.ShopifyOrderId == shopifyOrderId )
                .Include( r => r.Items )
                .ToListAsync();

            if (orderRows.Count == 0)
            {
                await _db.SaveChangesAsync();
                await RecalculateReportTotalsAsync( reportId );
                return;
            }

            List<VatReportRowItem> allItems = orderRows.SelectMany( r => r.Items ).ToList();
            decimal totalGoodsGross = VatReportHelpers.Round2( allItems.Sum( x => x.GrossAmount ) );
            decimal totalShippingGross = VatReportHelpers.Round2( orderRows.Sum( r => r.ShippingGrossAmount ) );

            // Group items by currently assigned VAT rate (0/5/23) and rebuild shipping distribution accordingly.
            Dictionary<decimal, decimal> goodsGrossByRate = allItems
                .GroupBy( i => i.AssignedVatRatePercent )
                .ToDictionary( g => g.Key, g => VatReportHelpers.Round2( g.Sum( x => x.GrossAmount ) ) );

            // Ensure we have rows for every encountered rate.
            Dictionary<decimal, VatReportRow> rowsByRate = orderRows
                .GroupBy( r => r.VatRatePercent )
                .ToDictionary( g => g.Key, g => g.First() );

            Dictionary<decimal, VatReportRow> targetRowsByRate = new();
            Dictionary<decimal, decimal> shippingGrossByRate = new();

            VatReportRow template = orderRows.First();
            foreach ((decimal rate, decimal goodsGross) in goodsGrossByRate)
            {
                if (rate != 0m && rate != 5m && rate != 23m) continue;

                if (!rowsByRate.TryGetValue( rate, out VatReportRow? target ))
                {
                    target = new VatReportRow
                    {
                        VatReportId = template.VatReportId,
                        ShopifyOrderId = template.ShopifyOrderId,
                        OrderNumber = template.OrderNumber,
                        OrderDateUtc = template.OrderDateUtc,
                        VatRatePercent = VatReportHelpers.Round2( rate ),
                        GrossAmount = 0m,
                        VatAmount = 0m,
                        NetAmount = 0m,
                        ShippingGrossAmount = 0m,
                        ShippingNetAmount = 0m,
                        InvoiceFileName = string.Empty,
                        InvoiceContentType = "application/pdf",
                        InvoiceData = null,
                        Items = new List<VatReportRowItem>()
                    };
                    _db.VatReportRows.Add( target );
                    rowsByRate[rate] = target;
                    orderRows.Add( target );
                }

                targetRowsByRate[rate] = target;

                decimal shippingForRate = totalGoodsGross > 0m
                    ? VatReportHelpers.Round2( totalShippingGross * (goodsGross / totalGoodsGross) )
                    : 0m;
                shippingGrossByRate[rate] = shippingForRate;
            }

            // Keep totals exact after rounding split.
            decimal assignedShippingGross = VatReportHelpers.Round2( shippingGrossByRate.Values.Sum() );
            decimal diff = VatReportHelpers.Round2( totalShippingGross - assignedShippingGross );
            if (diff != 0m && shippingGrossByRate.Count > 0)
            {
                // Add drift to the rate group with the biggest goods gross.
                decimal driftRate = shippingGrossByRate
                    .OrderByDescending( kv => goodsGrossByRate.TryGetValue( kv.Key, out decimal gg ) ? gg : 0m )
                    .Select( kv => kv.Key )
                    .First();
                shippingGrossByRate[driftRate] = VatReportHelpers.Round2( shippingGrossByRate[driftRate] + diff );
            }

            // Move items into correct VAT rows and recalculate row amounts from scratch.
            foreach (VatReportRowItem i in allItems)
            {
                decimal rate = i.AssignedVatRatePercent;
                if (!targetRowsByRate.TryGetValue( rate, out VatReportRow? target ))
                {
                    // Shouldn't happen due to goodsGrossByRate construction, but keep safe.
                    continue;
                }
                i.VatReportRow = target;
            }

            // Recalculate each row based on which items are assigned to it.
            foreach (VatReportRow r in orderRows.Where( x => x.ShopifyOrderId == shopifyOrderId ))
            {
                if (!targetRowsByRate.ContainsKey( r.VatRatePercent ))
                {
                    r.ShippingGrossAmount = 0m;
                    r.ShippingNetAmount = 0m;
                    r.GrossAmount = 0m;
                    r.VatAmount = 0m;
                    r.NetAmount = 0m;
                    continue;
                }

                decimal rate = r.VatRatePercent;
                List<VatReportRowItem> itemsForRate = allItems
                    .Where( x => x.AssignedVatRatePercent == rate )
                    .ToList();
                decimal goodsGross = VatReportHelpers.Round2( itemsForRate.Sum( x => x.GrossAmount ) );
                decimal shippingGross = shippingGrossByRate.TryGetValue( rate, out decimal sg ) ? sg : 0m;

                decimal vatRate = rate / 100m;
                decimal shippingNet = VatReportHelpers.Round2( shippingGross / (1m + vatRate) );
                decimal shippingVat = VatReportHelpers.Round2( shippingGross - shippingNet );

                decimal itemsVat = VatReportHelpers.Round2(
                    itemsForRate.Sum( x =>
                    {
                        decimal rRate = x.AssignedVatRatePercent / 100m;
                        return rRate <= 0m ? 0m : VatReportHelpers.Round2( x.GrossAmount * rRate / (1m + rRate) );
                    } )
                );

                decimal gross = VatReportHelpers.Round2( goodsGross + shippingGross );
                decimal vatAmount = VatReportHelpers.Round2( itemsVat + shippingVat );
                decimal netAmount = VatReportHelpers.Round2( gross - vatAmount );

                r.ShippingGrossAmount = VatReportHelpers.Round2( shippingGross );
                r.ShippingNetAmount = VatReportHelpers.Round2( shippingNet );
                r.GrossAmount = gross;
                r.VatAmount = vatAmount;
                r.NetAmount = netAmount;
            }

            await _db.SaveChangesAsync();
            await RecalculateReportTotalsAsync( reportId );
        }

    public async Task AddRowAsync( int reportId, VatReportRowCreateRequest request )
        {
            await _locks.EnsurePeriodUnlockedByReportIdAsync( reportId );
            if (string.IsNullOrWhiteSpace( request.OrderNumber ))
            {
                throw new InvalidOperationException( "Нумар замовы абавязковы." );
            }
            if (request.OrderDateUtc == default)
            {
                throw new InvalidOperationException( "Дата замовы абавязковая." );
            }
            if (request.VatRatePercent != 5m && request.VatRatePercent != 23m)
            {
                throw new InvalidOperationException( "Стаўка VAT павінна быць 5 або 23." );
            }
            if (request.GrossAmount < 0m || request.VatAmount < 0m || request.NetAmount < 0m)
            {
                throw new InvalidOperationException( "Сумы не могуць быць адмоўнымі." );
            }

            VatReport? report = await _db.VatReports.FirstOrDefaultAsync( r => r.Id == reportId );
            if (report is null)
            {
                throw new InvalidOperationException( "Справаздача не знойдзена." );
            }

            if (!string.IsNullOrWhiteSpace( request.ShopifyOrderId ))
            {
                DateTime orderDateUtc = DateTime.SpecifyKind( request.OrderDateUtc, DateTimeKind.Utc );
                int orderYear = orderDateUtc.Year;
                int orderMonth = orderDateUtc.Month;

                // Prefer the order's own month (may differ from the report period when
                // adding a historical Shopify order into another month's VAT report).
                VatReportRow? sourceRow = await _generation.TryResolveRowFromShopifyAsync(
                    orderYear,
                    orderMonth,
                    report.Type,
                    request.ShopifyOrderId.Trim(),
                    request.OrderNumber.Trim(),
                    request.VatRatePercent );

                if ((sourceRow is null || sourceRow.Items.Count == 0)
                    && (orderYear != report.PeriodYear || orderMonth != report.PeriodMonth))
                {
                    sourceRow = await _generation.TryResolveRowFromShopifyAsync(
                        report.PeriodYear,
                        report.PeriodMonth,
                        report.Type,
                        request.ShopifyOrderId.Trim(),
                        request.OrderNumber.Trim(),
                        request.VatRatePercent );
                }

                if (sourceRow is null || sourceRow.Items.Count == 0)
                {
                    throw new InvalidOperationException(
                        "Не ўдалося знайсці пазіцыі замовы ў Shopify для даты гэтай замовы." );
                }

                sourceRow.VatReportId = report.Id;
                _db.VatReportRows.Add( sourceRow );
                await _db.SaveChangesAsync();

                // Shopify stock already moved by the real order; ensure SyncOnSale Wydanie exists.
                try
                {
                    await EnsureOdooWydanieForReportRowItemsAsync(
                        sourceRow.ShopifyOrderId,
                        sourceRow.OrderNumber,
                        sourceRow.OrderDateUtc,
                        sourceRow.Items );
                }
                catch
                {
                    _db.VatReportRows.Remove( sourceRow );
                    await _db.SaveChangesAsync();
                    throw;
                }

                await RecalculateReportTotalsAsync( report.Id );
                return;
            }

            string? comment = string.IsNullOrWhiteSpace( request.Comment )
                ? null
                : request.Comment.Trim();
            if (comment is { Length: > 1024 })
            {
                comment = comment[..1024];
            }

            VatReportRow row = new()
            {
                VatReportId = report.Id,
                ShopifyOrderId = string.Empty,
                OrderNumber = request.OrderNumber.Trim(),
                OrderDateUtc = DateTime.SpecifyKind( request.OrderDateUtc, DateTimeKind.Utc ),
                VatRatePercent = VatReportHelpers.Round2( request.VatRatePercent ),
                GrossAmount = VatReportHelpers.Round2( request.GrossAmount ),
                VatAmount = VatReportHelpers.Round2( request.VatAmount ),
                NetAmount = VatReportHelpers.Round2( request.NetAmount ),
                ShippingGrossAmount = 0m,
                ShippingNetAmount = 0m,
                Comment = comment,
                Items = new List<VatReportRowItem>()
            };

            List<VatReportForeignRowItemCreateRequest> customItems =
                (request.Items ?? [])
                .Where( item => !string.IsNullOrWhiteSpace( item.ShopifyProductId ) && item.Quantity > 0 )
                .ToList();

            if (customItems.Count == 0 && string.IsNullOrWhiteSpace( comment ))
            {
                throw new InvalidOperationException(
                    "Для заказа без тавараў укажыце заметку." );
            }

            if (customItems.Count > 0)
            {
                foreach (VatReportForeignRowItemCreateRequest item in customItems)
                {
                    if (item.UnitPrice < 0m)
                    {
                        throw new InvalidOperationException( "Цана тавара не можа быць адмоўнай." );
                    }
                }

                string manualOrderId = $"manual-{Guid.NewGuid():N}";
                decimal goodsGross = 0m;
                foreach (VatReportForeignRowItemCreateRequest item in customItems)
                {
                    string productId = ShopifyIds.NormalizeProductId( item.ShopifyProductId.Trim() );
                    string variantId = string.IsNullOrWhiteSpace( item.ShopifyVariantId )
                        ? string.Empty
                        : ShopifyIds.NormalizeVariantId( item.ShopifyVariantId.Trim() );
                    string variantTitle = string.IsNullOrWhiteSpace( item.VariantTitle )
                        ? VatReportHelpers.ExtractVariantTitleFromProductLineTitle( item.ProductTitle )
                        : item.VariantTitle.Trim();
                    decimal lineGross = VatReportHelpers.Round2( item.UnitPrice * item.Quantity );
                    goodsGross += lineGross;
                    row.Items.Add( new VatReportRowItem
                    {
                        ShopifyProductId = productId,
                        ShopifyVariantId = variantId,
                        VariantTitle = variantTitle,
                        ProductTitle = string.IsNullOrWhiteSpace( item.ProductTitle )
                            ? productId
                            : item.ProductTitle.Trim(),
                        ProductType = (item.ProductType ?? string.Empty).Trim(),
                        Quantity = item.Quantity,
                        UnitPrice = VatReportHelpers.Round2( item.UnitPrice ),
                        GrossAmount = lineGross,
                        AssignedVatRatePercent = row.VatRatePercent,
                        AssignmentReason = "manual-poland-order"
                    } );
                }

                if (goodsGross <= 0m)
                {
                    throw new InvalidOperationException( "Сума замовы павінна быць больш за 0." );
                }

                // Prefer line totals when products are selected.
                row.ShopifyOrderId = manualOrderId;
                row.GrossAmount = goodsGross;
                decimal rate = row.VatRatePercent / 100m;
                row.VatAmount = VatReportHelpers.Round2( goodsGross - (goodsGross / (1m + rate)) );
                row.NetAmount = VatReportHelpers.Round2( goodsGross - row.VatAmount );

                _db.VatReportRows.Add( row );
                await _db.SaveChangesAsync();

                List<(string ProductId, string VariantId, int Quantity)> saleLines = row.Items
                    .Select( i => (i.ShopifyProductId, i.ShopifyVariantId, i.Quantity) )
                    .ToList();

                try
                {
                    await ApplyManualSaleStockEffectsAsync(
                        manualOrderId,
                        row.OrderNumber,
                        row.OrderDateUtc,
                        saleLines );
                }
                catch
                {
                    _db.VatReportRows.Remove( row );
                    await _db.SaveChangesAsync();
                    throw;
                }

                await RecalculateReportTotalsAsync( report.Id );
                return;
            }

            _db.VatReportRows.Add( row );
            await _db.SaveChangesAsync();

            await RecalculateReportTotalsAsync( report.Id );
        }

    /// <summary>
    /// Adds a Poland VAT row from custom line items without Shopify/Odoo stock side effects
    /// (used when stock was already moved, e.g. Bukinistka POS consignments).
    /// </summary>
    public async Task<VatReportRow> AddPolandManualRowWithoutStockEffectsAsync(
        int reportId,
        string orderNumber,
        DateTime orderDateUtc,
        decimal vatRatePercent,
        IReadOnlyList<VatReportForeignRowItemCreateRequest> items,
        string shopifyOrderIdPrefix = "manual-",
        string assignmentReason = "manual-poland-order" )
    {
        await _locks.EnsurePeriodUnlockedByReportIdAsync( reportId );

        if (string.IsNullOrWhiteSpace( orderNumber ))
        {
            throw new InvalidOperationException( "Нумар фактуры абавязковы." );
        }

        if (orderDateUtc == default)
        {
            throw new InvalidOperationException( "Дата фактуры абавязковая." );
        }

        if (vatRatePercent != 5m && vatRatePercent != 23m)
        {
            throw new InvalidOperationException( "Стаўка VAT павінна быць 5 або 23." );
        }

        VatReport? report = await _db.VatReports.FirstOrDefaultAsync( r => r.Id == reportId );
        if (report is null)
        {
            throw new InvalidOperationException( "Справаздача не знойдзена." );
        }

        if (!string.Equals( report.Type, VatReportType.Poland, StringComparison.OrdinalIgnoreCase ))
        {
            throw new InvalidOperationException( "Фактура Букіністкі дадаецца толькі ў польскую справаздачу." );
        }

        List<VatReportForeignRowItemCreateRequest> customItems = items
            .Where( item => !string.IsNullOrWhiteSpace( item.ShopifyProductId ) && item.Quantity > 0 )
            .ToList();
        if (customItems.Count == 0)
        {
            throw new InvalidOperationException( "Дадайце хаця б адзін тавар." );
        }

        foreach (VatReportForeignRowItemCreateRequest item in customItems)
        {
            if (item.UnitPrice < 0m)
            {
                throw new InvalidOperationException( "Цана тавара не можа быць адмоўнай." );
            }
        }

        string prefix = string.IsNullOrWhiteSpace( shopifyOrderIdPrefix )
            ? "manual-"
            : shopifyOrderIdPrefix.Trim();
        if (!prefix.StartsWith( "manual-", StringComparison.OrdinalIgnoreCase ))
        {
            prefix = "manual-" + prefix;
        }

        string manualOrderId = $"{prefix}{Guid.NewGuid():N}";
        decimal ratePercent = VatReportHelpers.Round2( vatRatePercent );
        VatReportRow row = new()
        {
            VatReportId = report.Id,
            ShopifyOrderId = manualOrderId,
            OrderNumber = orderNumber.Trim(),
            OrderDateUtc = DateTime.SpecifyKind( orderDateUtc, DateTimeKind.Utc ),
            VatRatePercent = ratePercent,
            GrossAmount = 0m,
            VatAmount = 0m,
            NetAmount = 0m,
            ShippingGrossAmount = 0m,
            ShippingNetAmount = 0m,
            Items = new List<VatReportRowItem>()
        };

        decimal goodsGross = 0m;
        foreach (VatReportForeignRowItemCreateRequest item in customItems)
        {
            string productId = ShopifyIds.NormalizeProductId( item.ShopifyProductId.Trim() );
            string variantId = string.IsNullOrWhiteSpace( item.ShopifyVariantId )
                ? string.Empty
                : ShopifyIds.NormalizeVariantId( item.ShopifyVariantId.Trim() );
            string variantTitle = string.IsNullOrWhiteSpace( item.VariantTitle )
                ? VatReportHelpers.ExtractVariantTitleFromProductLineTitle( item.ProductTitle )
                : item.VariantTitle.Trim();
            decimal lineGross = VatReportHelpers.Round2( item.UnitPrice * item.Quantity );
            goodsGross += lineGross;
            row.Items.Add( new VatReportRowItem
            {
                ShopifyProductId = productId,
                ShopifyVariantId = variantId,
                VariantTitle = variantTitle,
                ProductTitle = string.IsNullOrWhiteSpace( item.ProductTitle )
                    ? productId
                    : item.ProductTitle.Trim(),
                ProductType = (item.ProductType ?? string.Empty).Trim(),
                Quantity = item.Quantity,
                UnitPrice = VatReportHelpers.Round2( item.UnitPrice ),
                GrossAmount = lineGross,
                AssignedVatRatePercent = ratePercent,
                AssignmentReason = string.IsNullOrWhiteSpace( assignmentReason )
                    ? "manual-poland-order"
                    : assignmentReason.Trim()
            } );
        }

        if (goodsGross <= 0m)
        {
            throw new InvalidOperationException( "Сума фактуры павінна быць больш за 0." );
        }

        decimal rate = ratePercent / 100m;
        row.GrossAmount = goodsGross;
        row.VatAmount = VatReportHelpers.Round2( goodsGross - (goodsGross / (1m + rate)) );
        row.NetAmount = VatReportHelpers.Round2( goodsGross - row.VatAmount );

        _db.VatReportRows.Add( row );
        await _db.SaveChangesAsync();
        await RecalculateReportTotalsAsync( report.Id );
        return row;
    }

    /// <summary>
    /// Manual foreign VAT row(s) without Shopify/Odoo stock effects (consignment invoice after transfer).
    /// Returns the first created row id and the shared ShopifyOrderId.
    /// </summary>
    public async Task<(VatReport Report, VatReportRow FirstRow, string ShopifyOrderId, decimal GrossAmount)> AddForeignManualRowWithoutStockEffectsAsync(
        int periodYear,
        int periodMonth,
        string orderNumber,
        DateTime orderDateUtc,
        string deliveryName,
        string deliveryAddress,
        string countryCode,
        IReadOnlyList<VatReportForeignRowItemCreateRequest> items,
        string shopifyOrderIdPrefix = "manual-consign-" )
    {
        await _locks.EnsurePeriodUnlockedAsync( periodYear, periodMonth );

        if (string.IsNullOrWhiteSpace( orderNumber ))
        {
            throw new InvalidOperationException( "Нумар фактуры абавязковы." );
        }

        if (orderDateUtc == default)
        {
            throw new InvalidOperationException( "Дата фактуры абавязковая." );
        }

        string name = (deliveryName ?? string.Empty).Trim();
        string address = (deliveryAddress ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace( name ))
        {
            throw new InvalidOperationException( "Увядзіце імя / назву пакупніка." );
        }

        if (string.IsNullOrWhiteSpace( address ))
        {
            throw new InvalidOperationException( "Увядзіце адрас пакупніка." );
        }

        List<VatReportForeignRowItemCreateRequest> customItems = items
            .Where( item => !string.IsNullOrWhiteSpace( item.ShopifyProductId ) && item.Quantity > 0 )
            .ToList();
        if (customItems.Count == 0)
        {
            throw new InvalidOperationException( "Дадайце хаця б адзін тавар." );
        }

        foreach (VatReportForeignRowItemCreateRequest item in customItems)
        {
            if (item.UnitPrice < 0m)
            {
                throw new InvalidOperationException( "Цана тавара не можа быць адмоўнай." );
            }
        }

        VatReport foreignReport = await ResolveOrCreateForeignReportAsync( periodYear, periodMonth );
        await _locks.EnsurePeriodUnlockedByReportIdAsync( foreignReport.Id );

        string country = (countryCode ?? string.Empty).Trim().ToUpperInvariant();
        string encodedOrderNumber = VatReportHelpers.EncodeOrderNumberWithContact(
            orderNumber.Trim(),
            name,
            address,
            country );
        string prefix = string.IsNullOrWhiteSpace( shopifyOrderIdPrefix )
            ? "manual-consign-"
            : shopifyOrderIdPrefix.Trim();
        if (!prefix.StartsWith( "manual-", StringComparison.OrdinalIgnoreCase ))
        {
            prefix = "manual-" + prefix;
        }

        string shopifyOrderId = $"{prefix}{Guid.NewGuid():N}";
        DateTime dateUtc = DateTime.SpecifyKind( orderDateUtc, DateTimeKind.Utc );
        bool isEuDestination = IsEuCountryCode( country );
        Dictionary<string, decimal> supplyVatRates = await GetSupplyVatRatesAsync();

        Dictionary<decimal, decimal> grossByRate = new();
        Dictionary<decimal, List<VatReportRowItem>> itemsByRate = new();

        foreach (VatReportForeignRowItemCreateRequest item in customItems)
        {
            decimal lineGross = VatReportHelpers.Round2( item.UnitPrice * item.Quantity );
            if (lineGross <= 0m)
            {
                continue;
            }

            string productId = ShopifyIds.NormalizeProductId( item.ShopifyProductId.Trim() );
            string variantId = string.IsNullOrWhiteSpace( item.ShopifyVariantId )
                ? string.Empty
                : ShopifyIds.NormalizeVariantId( item.ShopifyVariantId.Trim() );
            string variantTitle = string.IsNullOrWhiteSpace( item.VariantTitle )
                ? VatReportHelpers.ExtractVariantTitleFromProductLineTitle( item.ProductTitle )
                : item.VariantTitle.Trim();
            (decimal classifiedRate, string classifiedReason) = ResolveVatRateForReportItem( productId, supplyVatRates );
            decimal assignedRate = !isEuDestination ? 0m : classifiedRate;
            string reason = !isEuDestination
                ? "non-eu-destination"
                : (string.IsNullOrWhiteSpace( classifiedReason ) ? "consignment-invoice" : classifiedReason);

            if (!grossByRate.ContainsKey( assignedRate ))
            {
                grossByRate[assignedRate] = 0m;
            }

            if (!itemsByRate.ContainsKey( assignedRate ))
            {
                itemsByRate[assignedRate] = new List<VatReportRowItem>();
            }

            grossByRate[assignedRate] += lineGross;
            itemsByRate[assignedRate].Add( new VatReportRowItem
            {
                ShopifyProductId = productId,
                ShopifyVariantId = variantId,
                VariantTitle = variantTitle,
                ProductTitle = string.IsNullOrWhiteSpace( item.ProductTitle ) ? productId : item.ProductTitle.Trim(),
                ProductType = (item.ProductType ?? string.Empty).Trim(),
                Quantity = item.Quantity,
                UnitPrice = VatReportHelpers.Round2( item.UnitPrice ),
                GrossAmount = lineGross,
                AssignedVatRatePercent = assignedRate,
                AssignmentReason = reason
            } );
        }

        decimal totalGross = grossByRate.Values.Sum();
        if (totalGross <= 0m)
        {
            throw new InvalidOperationException( "Сума фактуры павінна быць больш за 0." );
        }

        List<VatReportRow> createdRows = new();
        foreach ((decimal rate, decimal goodsGross) in grossByRate.OrderBy( x => x.Key ))
        {
            createdRows.Add( BuildManualForeignRow(
                foreignReport.Id,
                shopifyOrderId,
                encodedOrderNumber,
                dateUtc,
                rate,
                goodsGross,
                shippingGross: 0m,
                itemsByRate[rate] ) );
        }

        _db.VatReportRows.AddRange( createdRows );
        await _db.SaveChangesAsync();
        await RecalculateReportTotalsAsync( foreignReport.Id );
        return (foreignReport, createdRows[0], shopifyOrderId, totalGross);
    }

    public async Task DeleteRowAsync( int rowId )
        {
            await _locks.EnsurePeriodUnlockedByRowIdAsync( rowId );
            VatReportRow? row = await _db.VatReportRows
                .Include( r => r.Items )
                .Include( r => r.VatReport )
                .FirstOrDefaultAsync( r => r.Id == rowId );
            if (row is null)
            {
                throw new InvalidOperationException( "Радок справаздачы не знойдзены." );
            }

            int reportId = row.VatReportId;
            string shopifyOrderId = (row.ShopifyOrderId ?? string.Empty).Trim();
            bool isManualReportSale = shopifyOrderId.StartsWith( "manual-", StringComparison.OrdinalIgnoreCase );

            if (isManualReportSale)
            {
                List<VatReportRow> siblingRows = await _db.VatReportRows
                    .Include( r => r.Items )
                    .Where( r =>
                        r.VatReportId == reportId
                        && r.ShopifyOrderId == shopifyOrderId )
                    .ToListAsync();

                bool isBukinistkaPosInvoice =
                    shopifyOrderId.StartsWith( "manual-bukpos-", StringComparison.OrdinalIgnoreCase ) ||
                    siblingRows
                        .SelectMany( r => r.Items )
                        .Any( i => string.Equals(
                            i.AssignmentReason,
                            "bukinistka-pos-invoice",
                            StringComparison.OrdinalIgnoreCase ) );

                if (isBukinistkaPosInvoice)
                {
                    HashSet<int> rowIds = siblingRows.Select( r => r.Id ).ToHashSet();
                    List<KirmaBukinistkaPosSale> linkedSales = await _db.KirmaBukinistkaPosSales
                        .Where( s => s.VatReportRowId.HasValue && rowIds.Contains( s.VatReportRowId.Value ) )
                        .ToListAsync();
                    foreach (KirmaBukinistkaPosSale sale in linkedSales)
                    {
                        sale.IsInvoiced = false;
                        sale.InvoicedAtUtc = null;
                        sale.VatReportRowId = null;
                    }
                }
                else
                {
                    await _odooDeliverySync.CancelForManualSaleOrderAsync( shopifyOrderId );

                    ShopifySession shopifySession = ResolveShopifySessionForCashSale();
                    Dictionary<string, int> restoreByProduct = new( StringComparer.OrdinalIgnoreCase );
                    foreach (VatReportRow sibling in siblingRows)
                    {
                        foreach (VatReportRowItem item in sibling.Items)
                        {
                            string productId = ShopifyIds.NormalizeProductId( item.ShopifyProductId ).Trim();
                            if (string.IsNullOrWhiteSpace( productId ) || item.Quantity <= 0)
                            {
                                continue;
                            }

                            restoreByProduct[productId] =
                                restoreByProduct.GetValueOrDefault( productId ) + item.Quantity;
                        }
                    }

                    foreach ((string productId, int qty) in restoreByProduct)
                    {
                        await _shopifyInventory.ApplyInventoryDeltaByProductKeyAsync(
                            shopifySession.Shop,
                            shopifySession.AccessToken,
                            productId,
                            qty );
                    }
                }

                _db.VatReportRows.RemoveRange( siblingRows );
            }
            else
            {
                _db.VatReportRows.Remove( row );
            }

            await _db.SaveChangesAsync();

            await RecalculateReportTotalsAsync( reportId );
        }

    public async Task ReplaceManualRowItemsAsync(
        int rowId,
        VatReportManualRowItemsReplaceRequest request )
    {
        await _locks.EnsurePeriodUnlockedByRowIdAsync( rowId );

        VatReportRow? row = await _db.VatReportRows
            .Include( r => r.Items )
            .Include( r => r.VatReport )
            .FirstOrDefaultAsync( r => r.Id == rowId );
        if (row is null)
        {
            throw new InvalidOperationException( "Радок справаздачы не знойдзены." );
        }

        if (!IsManualReportRow( row ))
        {
            throw new InvalidOperationException(
                "Рэдагаваць кнігі можна толькі ў ручных заказах." );
        }

        List<VatReportForeignRowItemCreateRequest> items =
            (request.Items ?? [])
            .Where( item => !string.IsNullOrWhiteSpace( item.ShopifyProductId ) && item.Quantity > 0 )
            .ToList();

        foreach (VatReportForeignRowItemCreateRequest item in items)
        {
            if (item.UnitPrice < 0m)
            {
                throw new InvalidOperationException( "Цана тавара не можа быць адмоўнай." );
            }
        }

        string? orderNumberOverride = null;
        if (request.OrderNumber is not null)
        {
            string newBase = request.OrderNumber.Trim();
            if (string.IsNullOrWhiteSpace( newBase ))
            {
                throw new InvalidOperationException( "Нумар заказа не можа быць пустым." );
            }

            orderNumberOverride = newBase;
            row.OrderNumber = RebuildEncodedOrderNumber( row.OrderNumber, newBase );
        }

        string reportType = (row.VatReport.Type ?? string.Empty).Trim();
        if (string.Equals( reportType, VatReportType.Foreign, StringComparison.OrdinalIgnoreCase ))
        {
            await ReplaceManualForeignOrderItemsAsync( row, items, orderNumberOverride );
            return;
        }

        await ReplaceManualPolandRowItemsAsync( row, items );
    }

    private static bool IsManualReportRow( VatReportRow row )
    {
        string id = (row.ShopifyOrderId ?? string.Empty).Trim();
        return id.Length == 0
            || id.StartsWith( "manual-", StringComparison.OrdinalIgnoreCase );
    }

    private static string RebuildEncodedOrderNumber( string? existingEncoded, string newOrderNumberBase )
    {
        (
            _,
            string deliveryName,
            string deliveryAddress,
            string countryCode
        ) = VatReportHelpers.ParseOrderNumberAndContact( existingEncoded ?? string.Empty );

        return VatReportHelpers.EncodeOrderNumberWithContact(
            newOrderNumberBase.Trim(),
            deliveryName,
            deliveryAddress,
            countryCode );
    }

    private async Task ReplaceManualPolandRowItemsAsync(
        VatReportRow row,
        List<VatReportForeignRowItemCreateRequest> items )
    {
        int reportId = row.VatReportId;
        string existingOrderId = (row.ShopifyOrderId ?? string.Empty).Trim();
        bool hadManualSaleId = existingOrderId.StartsWith(
            "manual-",
            StringComparison.OrdinalIgnoreCase );

        List<(string ProductId, string VariantId, int Quantity)> oldSaleLines = row.Items
            .Where( i => i.Quantity > 0 && !string.IsNullOrWhiteSpace( i.ShopifyProductId ) )
            .Select( i => (i.ShopifyProductId, i.ShopifyVariantId, i.Quantity) )
            .ToList();

        if (row.Items.Count > 0)
        {
            _db.VatReportRowItems.RemoveRange( row.Items );
            row.Items.Clear();
        }

        string orderId = existingOrderId;
        if (items.Count > 0 && !hadManualSaleId)
        {
            orderId = $"manual-{Guid.NewGuid():N}";
            row.ShopifyOrderId = orderId;
        }

        decimal goodsGross = 0m;
        foreach (VatReportForeignRowItemCreateRequest item in items)
        {
            string productId = ShopifyIds.NormalizeProductId( item.ShopifyProductId.Trim() );
            string variantId = string.IsNullOrWhiteSpace( item.ShopifyVariantId )
                ? string.Empty
                : ShopifyIds.NormalizeVariantId( item.ShopifyVariantId.Trim() );
            string variantTitle = string.IsNullOrWhiteSpace( item.VariantTitle )
                ? VatReportHelpers.ExtractVariantTitleFromProductLineTitle( item.ProductTitle )
                : item.VariantTitle.Trim();
            decimal lineGross = VatReportHelpers.Round2( item.UnitPrice * item.Quantity );
            goodsGross += lineGross;
            row.Items.Add( new VatReportRowItem
            {
                ShopifyProductId = productId,
                ShopifyVariantId = variantId,
                VariantTitle = variantTitle,
                ProductTitle = string.IsNullOrWhiteSpace( item.ProductTitle )
                    ? productId
                    : item.ProductTitle.Trim(),
                ProductType = (item.ProductType ?? string.Empty).Trim(),
                Quantity = item.Quantity,
                UnitPrice = VatReportHelpers.Round2( item.UnitPrice ),
                GrossAmount = lineGross,
                AssignedVatRatePercent = row.VatRatePercent,
                AssignmentReason = "manual-poland-order"
            } );
        }

        if (items.Count > 0)
        {
            row.GrossAmount = goodsGross;
            decimal rate = row.VatRatePercent / 100m;
            row.VatAmount = VatReportHelpers.Round2( goodsGross - (goodsGross / (1m + rate)) );
            row.NetAmount = VatReportHelpers.Round2( goodsGross - row.VatAmount );
        }
        else
        {
            // Keep user-entered amounts when clearing books (amount-only manual).
            row.ShopifyOrderId = string.Empty;
        }

        await _db.SaveChangesAsync();

        List<(string ProductId, string VariantId, int Quantity)> newSaleLines = row.Items
            .Where( i => i.Quantity > 0 && !string.IsNullOrWhiteSpace( i.ShopifyProductId ) )
            .Select( i => (i.ShopifyProductId, i.ShopifyVariantId, i.Quantity) )
            .ToList();

        string syncOrderId = hadManualSaleId ? existingOrderId : orderId;
        if (hadManualSaleId || newSaleLines.Count > 0)
        {
            await ReplaceManualSaleStockEffectsAsync(
                syncOrderId,
                row.OrderNumber,
                row.OrderDateUtc,
                oldSaleLines,
                newSaleLines );
        }

        await RecalculateReportTotalsAsync( reportId );
    }

    private async Task ReplaceManualForeignOrderItemsAsync(
        VatReportRow anchorRow,
        List<VatReportForeignRowItemCreateRequest> items,
        string? orderNumberOverride = null )
    {
        if (items.Count == 0)
        {
            throw new InvalidOperationException( "Дадайце хаця б адзін тавар." );
        }

        int reportId = anchorRow.VatReportId;
        string shopifyOrderId = (anchorRow.ShopifyOrderId ?? string.Empty).Trim();
        if (!shopifyOrderId.StartsWith( "manual-", StringComparison.OrdinalIgnoreCase ))
        {
            shopifyOrderId = $"manual-{Guid.NewGuid():N}";
        }

        List<VatReportRow> siblingRows = await _db.VatReportRows
            .Include( r => r.Items )
            .Where( r =>
                r.VatReportId == reportId
                && r.ShopifyOrderId == anchorRow.ShopifyOrderId )
            .ToListAsync();

        if (siblingRows.Count == 0)
        {
            siblingRows = [anchorRow];
        }

        decimal shippingGross = siblingRows.Sum( r => r.ShippingGrossAmount );
        DateTime orderDateUtc = anchorRow.OrderDateUtc;
        (
            string orderNumber,
            string deliveryName,
            string deliveryAddress,
            string countryCode
        ) = VatReportHelpers.ParseOrderNumberAndContact( anchorRow.OrderNumber );

        if (!string.IsNullOrWhiteSpace( orderNumberOverride ))
        {
            orderNumber = orderNumberOverride.Trim();
        }
        else if (string.IsNullOrWhiteSpace( orderNumber ))
        {
            orderNumber = (anchorRow.OrderNumber ?? string.Empty).Trim();
        }

        List<(string ProductId, string VariantId, int Quantity)> oldSaleLines = siblingRows
            .SelectMany( r => r.Items )
            .Where( i => i.Quantity > 0 && !string.IsNullOrWhiteSpace( i.ShopifyProductId ) )
            .Select( i => (i.ShopifyProductId, i.ShopifyVariantId, i.Quantity) )
            .ToList();

        _db.VatReportRows.RemoveRange( siblingRows );
        await _db.SaveChangesAsync();

        string encodedOrderNumber = VatReportHelpers.EncodeOrderNumberWithContact(
            orderNumber,
            deliveryName,
            deliveryAddress,
            countryCode );
        bool isEuDestination = IsEuCountryCode( countryCode );
        Dictionary<string, decimal> supplyVatRates = await GetSupplyVatRatesAsync();

        Dictionary<decimal, decimal> grossByRate = new();
        Dictionary<decimal, List<VatReportRowItem>> itemsByRate = new();

        foreach (VatReportForeignRowItemCreateRequest item in items)
        {
            decimal lineGross = VatReportHelpers.Round2( item.UnitPrice * item.Quantity );
            if (lineGross <= 0m) continue;

            string productId = ShopifyIds.NormalizeProductId( item.ShopifyProductId.Trim() );
            string variantId = string.IsNullOrWhiteSpace( item.ShopifyVariantId )
                ? string.Empty
                : ShopifyIds.NormalizeVariantId( item.ShopifyVariantId.Trim() );
            string variantTitle = string.IsNullOrWhiteSpace( item.VariantTitle )
                ? VatReportHelpers.ExtractVariantTitleFromProductLineTitle( item.ProductTitle )
                : item.VariantTitle.Trim();
            (decimal classifiedRate, string classifiedReason) =
                ResolveVatRateForReportItem( productId, supplyVatRates );
            decimal assignedRate = !isEuDestination ? 0m : classifiedRate;
            string reason = !isEuDestination ? "non-eu-destination" : classifiedReason;

            if (!grossByRate.ContainsKey( assignedRate )) grossByRate[assignedRate] = 0m;
            if (!itemsByRate.ContainsKey( assignedRate ))
                itemsByRate[assignedRate] = new List<VatReportRowItem>();
            grossByRate[assignedRate] += lineGross;
            itemsByRate[assignedRate].Add( new VatReportRowItem
            {
                ShopifyProductId = productId,
                ShopifyVariantId = variantId,
                VariantTitle = variantTitle,
                ProductTitle = string.IsNullOrWhiteSpace( item.ProductTitle )
                    ? productId
                    : item.ProductTitle.Trim(),
                ProductType = (item.ProductType ?? string.Empty).Trim(),
                Quantity = item.Quantity,
                UnitPrice = VatReportHelpers.Round2( item.UnitPrice ),
                GrossAmount = lineGross,
                AssignedVatRatePercent = assignedRate,
                AssignmentReason = reason
            } );
        }

        decimal totalGross = grossByRate.Values.Sum();
        if (totalGross <= 0m)
        {
            throw new InvalidOperationException( "Сума замовы павінна быць больш за 0." );
        }

        List<VatReportRow> createdRows = new();
        foreach ((decimal rate, decimal goodsGross) in grossByRate.OrderBy( x => x.Key ))
        {
            decimal shippingForRate = totalGross > 0m
                ? VatReportHelpers.Round2( shippingGross * (goodsGross / totalGross) )
                : 0m;
            createdRows.Add( BuildManualForeignRow(
                reportId,
                shopifyOrderId,
                encodedOrderNumber,
                orderDateUtc,
                rate,
                goodsGross,
                shippingForRate,
                itemsByRate[rate]
            ) );
        }

        if (grossByRate.Count > 1 && shippingGross > 0m)
        {
            decimal assigned = createdRows.Sum( r => r.ShippingGrossAmount );
            decimal diff = VatReportHelpers.Round2( shippingGross - assigned );
            if (diff != 0m)
            {
                VatReportRow target = createdRows[^1];
                target.ShippingGrossAmount = VatReportHelpers.Round2( target.ShippingGrossAmount + diff );
                RecalculateForeignRowAmounts( target );
            }
        }

        _db.VatReportRows.AddRange( createdRows );
        await _db.SaveChangesAsync();

        List<(string ProductId, string VariantId, int Quantity)> newSaleLines = createdRows
            .SelectMany( r => r.Items )
            .Where( i => i.Quantity > 0 && !string.IsNullOrWhiteSpace( i.ShopifyProductId ) )
            .Select( i => (i.ShopifyProductId, i.ShopifyVariantId, i.Quantity) )
            .ToList();

        try
        {
            await ReplaceManualSaleStockEffectsAsync(
                shopifyOrderId,
                orderNumber,
                orderDateUtc,
                oldSaleLines,
                newSaleLines );
        }
        catch
        {
            _db.VatReportRows.RemoveRange( createdRows );
            await _db.SaveChangesAsync();
            throw;
        }

        await RecalculateReportTotalsAsync( reportId );
    }

    private async Task RestoreManualSaleStockAsync(
        string shopifyOrderId,
        IReadOnlyList<VatReportRow> rows )
    {
        if (string.IsNullOrWhiteSpace( shopifyOrderId )
            || !shopifyOrderId.StartsWith( "manual-", StringComparison.OrdinalIgnoreCase ))
        {
            return;
        }

        await _odooDeliverySync.CancelForManualSaleOrderAsync( shopifyOrderId );

        ShopifySession shopifySession = ResolveShopifySessionForCashSale();
        Dictionary<string, int> restoreByProduct = new( StringComparer.OrdinalIgnoreCase );
        foreach (VatReportRow sibling in rows)
        {
            foreach (VatReportRowItem item in sibling.Items)
            {
                string productId = ShopifyIds.NormalizeProductId( item.ShopifyProductId ).Trim();
                if (string.IsNullOrWhiteSpace( productId ) || item.Quantity <= 0)
                {
                    continue;
                }

                restoreByProduct[productId] =
                    restoreByProduct.GetValueOrDefault( productId ) + item.Quantity;
            }
        }

        if (restoreByProduct.Count > 0)
        {
            await _shopifyInventory.ApplyInventoryDeltasByProductKeyAsync(
                shopifySession.Shop,
                shopifySession.AccessToken,
                restoreByProduct );
        }
    }

    /// <summary>
    /// Replaces stock effects for a manual order using net Shopify deltas (not restore-all + apply-all)
    /// so edits with many unchanged lines do not time out the gateway.
    /// </summary>
    private async Task ReplaceManualSaleStockEffectsAsync(
        string syncOrderId,
        string note,
        DateTime soldAtUtc,
        IReadOnlyList<(string ProductId, string VariantId, int Quantity)> oldLines,
        IReadOnlyList<(string ProductId, string VariantId, int Quantity)> newLines )
    {
        string orderId = (syncOrderId ?? string.Empty).Trim();
        bool isManualOrder = orderId.StartsWith( "manual-", StringComparison.OrdinalIgnoreCase );

        if (isManualOrder && oldLines.Count > 0)
        {
            await _odooDeliverySync.CancelForManualSaleOrderAsync( orderId );
        }

        Dictionary<string, int> netByProduct = new( StringComparer.OrdinalIgnoreCase );
        foreach ((string productId, _, int quantity) in oldLines)
        {
            string normalized = ShopifyIds.NormalizeProductId( productId ).Trim();
            if (string.IsNullOrWhiteSpace( normalized ) || quantity <= 0)
            {
                continue;
            }

            // Restore previously sold units.
            netByProduct[normalized] = netByProduct.GetValueOrDefault( normalized ) + quantity;
        }

        foreach ((string productId, _, int quantity) in newLines)
        {
            string normalized = ShopifyIds.NormalizeProductId( productId ).Trim();
            if (string.IsNullOrWhiteSpace( normalized ) || quantity <= 0)
            {
                continue;
            }

            // Deduct newly sold units.
            netByProduct[normalized] = netByProduct.GetValueOrDefault( normalized ) - quantity;
        }

        Dictionary<string, int> nonZero = netByProduct
            .Where( entry => entry.Value != 0 )
            .ToDictionary( entry => entry.Key, entry => entry.Value, StringComparer.OrdinalIgnoreCase );

        if (nonZero.Count > 0)
        {
            ShopifySession shopifySession = ResolveShopifySessionForCashSale();
            await _shopifyInventory.ApplyInventoryDeltasByProductKeyAsync(
                shopifySession.Shop,
                shopifySession.AccessToken,
                nonZero );
        }

        if (newLines.Count > 0 && !string.IsNullOrWhiteSpace( orderId ))
        {
            try
            {
                await _odooDeliverySync.CreateForManualSaleOrderAsync(
                    orderId,
                    note,
                    soldAtUtc,
                    newLines );
            }
            catch
            {
                if (nonZero.Count > 0)
                {
                    try
                    {
                        ShopifySession shopifySession = ResolveShopifySessionForCashSale();
                        Dictionary<string, int> undo = nonZero.ToDictionary(
                            entry => entry.Key,
                            entry => -entry.Value,
                            StringComparer.OrdinalIgnoreCase );
                        await _shopifyInventory.ApplyInventoryDeltasByProductKeyAsync(
                            shopifySession.Shop,
                            shopifySession.AccessToken,
                            undo );
                    }
                    catch
                    {
                        // Best-effort undo.
                    }
                }

                throw;
            }
        }
    }

    public async Task<int> AddExpenseAsync( int reportId, VatReportExpenseCreateRequest request )
        {
            await _locks.EnsurePeriodUnlockedByReportIdAsync( reportId );

            VatReport? report = await _db.VatReports.FirstOrDefaultAsync( r => r.Id == reportId );
            if (report is null)
            {
                throw new InvalidOperationException( "Справаздача не знойдзена." );
            }

            if (!string.Equals( report.Type, VatReportType.Poland, StringComparison.OrdinalIgnoreCase ))
            {
                throw new InvalidOperationException( "Расходы можна дадаваць толькі ў польскую справаздачу." );
            }

            ResolvedExpensePayload payload = await ResolveExpensePayloadAsync( request );

            VatReportExpense expense = new()
            {
                VatReportId = reportId,
                ExpenseInvoiceTypeId = payload.InvoiceType.Id,
                GrossAmount = payload.Gross,
                VatAmount = payload.Vat,
                NetAmount = payload.Net,
                ExpenseDateUtc = payload.ExpenseDateUtc,
                Comment = payload.Comment,
                InvoiceNumber = payload.InvoiceNumber,
                IsPaid = payload.IsPaid,
                IsByProsvet = payload.IsByProsvet,
                IncludeVatInTotal = payload.IncludeVatInTotal,
                SupplierId = payload.SupplierId,
                CreatedAtUtc = DateTime.UtcNow
            };

            foreach (VatReportExpenseProductCreateRequest line in payload.ProductLines)
            {
                expense.Products.Add( CreateExpenseProduct( line ) );
            }

            _db.VatReportExpenses.Add( expense );
            await _db.SaveChangesAsync();
            await _financeSync.SyncPeriodForReportIdAsync( reportId );
            return expense.Id;
        }

    public async Task UpdateExpenseAsync( int expenseId, VatReportExpenseCreateRequest request )
        {
            await _locks.EnsurePeriodUnlockedByExpenseIdAsync( expenseId );

            VatReportExpense? expense = await _db.VatReportExpenses
                .Include( x => x.Products )
                .Include( x => x.VatReport )
                .FirstOrDefaultAsync( x => x.Id == expenseId );
            if (expense is null)
            {
                throw new InvalidOperationException( "Расход не знойдзены." );
            }

            if (!string.Equals( expense.VatReport.Type, VatReportType.Poland, StringComparison.OrdinalIgnoreCase ))
            {
                throw new InvalidOperationException( "Расходы можна змяняць толькі ў польскую справаздачу." );
            }

            ResolvedExpensePayload payload = await ResolveExpensePayloadAsync( request );

            expense.ExpenseInvoiceTypeId = payload.InvoiceType.Id;
            expense.GrossAmount = payload.Gross;
            expense.VatAmount = payload.Vat;
            expense.NetAmount = payload.Net;
            expense.ExpenseDateUtc = payload.ExpenseDateUtc;
            expense.Comment = payload.Comment;
            expense.InvoiceNumber = payload.InvoiceNumber;
            expense.IsPaid = payload.IsPaid;
            expense.IsByProsvet = payload.IsByProsvet;
            expense.IncludeVatInTotal = payload.IncludeVatInTotal;
            expense.SupplierId = payload.SupplierId;

            _db.VatReportExpenseProducts.RemoveRange( expense.Products );
            expense.Products.Clear();
            foreach (VatReportExpenseProductCreateRequest line in payload.ProductLines)
            {
                expense.Products.Add( CreateExpenseProduct( line ) );
            }

            await _db.SaveChangesAsync();
            await _financeSync.SyncPeriodForReportIdAsync( expense.VatReportId );
        }

    public async Task UpdateExpensePaidAsync( int expenseId, bool isPaid )
        {
            await _locks.EnsurePeriodUnlockedByExpenseIdAsync( expenseId );

            VatReportExpense? expense = await _db.VatReportExpenses
                .Include( x => x.VatReport )
                .FirstOrDefaultAsync( x => x.Id == expenseId );
            if (expense is null)
            {
                throw new InvalidOperationException( "Расход не знойдзены." );
            }

            if (!string.Equals( expense.VatReport.Type, VatReportType.Poland, StringComparison.OrdinalIgnoreCase ))
            {
                throw new InvalidOperationException( "Расходы можна змяняць толькі ў польскую справаздачу." );
            }

            expense.IsPaid = isPaid;
            await _db.SaveChangesAsync();
            await _financeSync.SyncPeriodForReportIdAsync( expense.VatReportId );
        }

    public async Task UploadExpenseInvoiceAsync( int expenseId, string fileName, string contentType, byte[] data )
        {
            await _locks.EnsurePeriodUnlockedByExpenseIdAsync( expenseId );
            VatReportExpense? expense = await _db.VatReportExpenses.FirstOrDefaultAsync( x => x.Id == expenseId );
            if (expense is null)
            {
                throw new InvalidOperationException( "Расход не знойдзены." );
            }
            if (data.Length == 0)
            {
                throw new InvalidOperationException( "Файл пусты." );
            }
            if (data.Length > 10 * 1024 * 1024)
            {
                throw new InvalidOperationException( "Файл занадта вялікі. Максімум 10 MB." );
            }

            expense.InvoiceFileName = fileName;
            expense.InvoiceContentType = contentType;
            expense.InvoiceData = data;
            await _db.SaveChangesAsync();
        }

    public async Task<(string FileName, string ContentType, byte[] Data)> GetExpenseInvoiceAsync( int expenseId )
        {
            VatReportExpense? expense = await _db.VatReportExpenses.FirstOrDefaultAsync( x => x.Id == expenseId );
            if (expense is null)
            {
                throw new InvalidOperationException( "Расход не знойдзены." );
            }
            if (expense.InvoiceData is null || expense.InvoiceData.Length == 0)
            {
                throw new InvalidOperationException( "Фактура для гэтага расходу не загружана." );
            }

            return (
                string.IsNullOrWhiteSpace( expense.InvoiceFileName ) ? $"expense-{expense.Id}.pdf" : expense.InvoiceFileName,
                string.IsNullOrWhiteSpace( expense.InvoiceContentType ) ? "application/pdf" : expense.InvoiceContentType,
                expense.InvoiceData
            );
        }

    public async Task DeleteExpenseAsync( int expenseId )
        {
            await _locks.EnsurePeriodUnlockedByExpenseIdAsync( expenseId );
            VatReportExpense? expense = await _db.VatReportExpenses
                .Include( x => x.VatReport )
                .FirstOrDefaultAsync( x => x.Id == expenseId );
            if (expense is null)
            {
                throw new InvalidOperationException( "Расход не знойдзены." );
            }

            int reportId = expense.VatReportId;
            _db.VatReportExpenses.Remove( expense );
            await _db.SaveChangesAsync();
            await _financeSync.SyncPeriodForReportIdAsync( reportId );
        }

    public async Task UploadRowInvoiceAsync( int rowId, string fileName, string contentType, byte[] data )
        {
            await _locks.EnsurePeriodUnlockedByRowIdAsync( rowId );
            VatReportRow? row = await _db.VatReportRows.FirstOrDefaultAsync( r => r.Id == rowId );
            if (row is null)
            {
                throw new InvalidOperationException( "Радок справаздачы не знойдзены." );
            }
            if (data.Length == 0)
            {
                throw new InvalidOperationException( "Файл пусты." );
            }
            if (data.Length > 10 * 1024 * 1024)
            {
                throw new InvalidOperationException( "Файл занадта вялікі. Максімум 10 MB." );
            }

            row.InvoiceFileName = fileName;
            row.InvoiceContentType = contentType;
            row.InvoiceData = data;
            await _db.SaveChangesAsync();
        }

    public async Task<(string FileName, string ContentType, byte[] Data)> GetRowInvoiceAsync( int rowId )
        {
            VatReportRow? row = await _db.VatReportRows.FirstOrDefaultAsync( r => r.Id == rowId );
            if (row is null)
            {
                throw new InvalidOperationException( "Радок справаздачы не знойдзены." );
            }
            if (row.InvoiceData is null || row.InvoiceData.Length == 0)
            {
                throw new InvalidOperationException( "Фактура для гэтага радка не загружана." );
            }

            return (
                string.IsNullOrWhiteSpace( row.InvoiceFileName ) ? $"invoice-{row.Id}.pdf" : row.InvoiceFileName,
                string.IsNullOrWhiteSpace( row.InvoiceContentType ) ? "application/pdf" : row.InvoiceContentType,
                row.InvoiceData
            );
        }

    public async Task<int> AddCashSaleAsync( int reportId, VatReportCashSaleCreateRequest request )
    {
        await _locks.EnsurePeriodUnlockedByReportIdAsync( reportId );
        if (string.IsNullOrWhiteSpace( request.ShopifyProductId ))
        {
            throw new InvalidOperationException( "Выберыце тавар." );
        }
        if (request.Quantity <= 0)
        {
            throw new InvalidOperationException( "Колькасць павінна быць больш за 0." );
        }
        if (request.UnitPrice < 0m)
        {
            throw new InvalidOperationException( "Цана не можа быць адмоўнай." );
        }

        VatReport? report = await _db.VatReports.FirstOrDefaultAsync( r => r.Id == reportId );
        if (report is null)
        {
            throw new InvalidOperationException( "Справаздача не знойдзена." );
        }
        if (!string.Equals( report.Type, VatReportType.Poland, StringComparison.OrdinalIgnoreCase ))
        {
            throw new InvalidOperationException( "Наяўныя продажы даступныя толькі ў польскай справаздачы." );
        }

        string productId = ShopifyIds.NormalizeProductId( request.ShopifyProductId.Trim() );
        string variantId = string.IsNullOrWhiteSpace( request.ShopifyVariantId )
            ? string.Empty
            : ShopifyIds.NormalizeVariantId( request.ShopifyVariantId.Trim() );
        string title = string.IsNullOrWhiteSpace( request.ProductTitle ) ? productId : request.ProductTitle.Trim();
        decimal unitPrice = VatReportHelpers.Round2( request.UnitPrice );
        decimal gross = VatReportHelpers.Round2( unitPrice * request.Quantity );

        VatReportCashSale sale = new()
        {
            VatReportId = reportId,
            ShopifyProductId = productId,
            ShopifyVariantId = variantId,
            ProductTitle = title,
            Quantity = request.Quantity,
            UnitPrice = unitPrice,
            GrossAmount = gross,
            CreatedAtUtc = DateTime.UtcNow
        };
        _db.VatReportCashSales.Add( sale );
        await _db.SaveChangesAsync();

        ShopifySession shopifySession = ResolveShopifySessionForCashSale();
        bool shopifyApplied = false;
        try
        {
            await _shopifyInventory.ApplyInventoryDeltaByProductKeyAsync(
                shopifySession.Shop,
                shopifySession.AccessToken,
                productId,
                -request.Quantity );
            shopifyApplied = true;

            await _odooDeliverySync.CreateForCashSaleAsync(
                sale.Id,
                productId,
                variantId,
                request.Quantity,
                sale.CreatedAtUtc );
        }
        catch
        {
            try
            {
                await _odooDeliverySync.CancelForCashSaleAsync( sale.Id );
            }
            catch
            {
                // Best-effort; original error is rethrown below.
            }

            if (shopifyApplied)
            {
                try
                {
                    await _shopifyInventory.ApplyInventoryDeltaByProductKeyAsync(
                        shopifySession.Shop,
                        shopifySession.AccessToken,
                        productId,
                        request.Quantity );
                }
                catch
                {
                    // Best-effort restore; original error is rethrown below.
                }
            }

            _db.VatReportCashSales.Remove( sale );
            await _db.SaveChangesAsync();
            throw;
        }

        await _financeSync.SyncPeriodForReportIdAsync( reportId );
        return sale.Id;
    }

    public async Task DeleteCashSaleAsync( int cashSaleId )
    {
        await _locks.EnsurePeriodUnlockedByCashSaleIdAsync( cashSaleId );
        VatReportCashSale? sale = await _db.VatReportCashSales.FirstOrDefaultAsync( x => x.Id == cashSaleId );
        if (sale is null)
        {
            throw new InvalidOperationException( "Запіс наяўнай продажы не знойдзены." );
        }

        int reportId = sale.VatReportId;

        await _odooDeliverySync.CancelForCashSaleAsync( cashSaleId );

        ShopifySession shopifySession = ResolveShopifySessionForCashSale();
        await _shopifyInventory.ApplyInventoryDeltaByProductKeyAsync(
            shopifySession.Shop,
            shopifySession.AccessToken,
            sale.ShopifyProductId,
            sale.Quantity );

        _db.VatReportCashSales.Remove( sale );
        await _db.SaveChangesAsync();
        await _financeSync.SyncPeriodForReportIdAsync( reportId );
    }

    private ShopifySession ResolveShopifySessionForCashSale()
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

    public async Task<string> AddForeignRowAsync( int reportId, VatReportForeignRowCreateRequest request )
    {
        await _locks.EnsurePeriodUnlockedByReportIdAsync( reportId );

        string orderNumber = (request.OrderNumber ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace( orderNumber ))
        {
            throw new InvalidOperationException( "Нумар замовы абавязковы." );
        }
        if (request.OrderDateUtc == default)
        {
            throw new InvalidOperationException( "Дата замовы абавязковая." );
        }

        string deliveryName = (request.DeliveryName ?? string.Empty).Trim();
        string deliveryAddress = (request.DeliveryAddress ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace( deliveryName ))
        {
            throw new InvalidOperationException( "Увядзіце імя атрымальніка." );
        }
        if (string.IsNullOrWhiteSpace( deliveryAddress ))
        {
            throw new InvalidOperationException( "Увядзіце адрас дастаўкі." );
        }

        List<VatReportForeignRowItemCreateRequest> items = request.Items ?? new List<VatReportForeignRowItemCreateRequest>();
        if (items.Count == 0)
        {
            throw new InvalidOperationException( "Дадайце хаця б адзін тавар." );
        }

        foreach (VatReportForeignRowItemCreateRequest item in items)
        {
            if (string.IsNullOrWhiteSpace( item.ShopifyProductId ))
            {
                throw new InvalidOperationException( "У кожнага тавара павінен быць выбраны прадукт." );
            }
            if (item.Quantity <= 0)
            {
                throw new InvalidOperationException( "Колькасць тавара павінна быць больш за 0." );
            }
            if (item.UnitPrice < 0m)
            {
                throw new InvalidOperationException( "Цана тавара не можа быць адмоўнай." );
            }
        }

        VatReport? baseReport = await _db.VatReports.FirstOrDefaultAsync( r => r.Id == reportId );
        if (baseReport is null)
        {
            throw new InvalidOperationException( "Справаздача не знойдзена." );
        }

        VatReport foreignReport = await ResolveOrCreateForeignReportAsync( baseReport.PeriodYear, baseReport.PeriodMonth );
        await _locks.EnsurePeriodUnlockedByReportIdAsync( foreignReport.Id );

        string countryCode = (request.CountryCode ?? string.Empty).Trim().ToUpperInvariant();
        string encodedOrderNumber = VatReportHelpers.EncodeOrderNumberWithContact(
            orderNumber,
            deliveryName,
            deliveryAddress,
            countryCode
        );
        string shopifyOrderId = $"manual-{Guid.NewGuid():N}";
        DateTime orderDateUtc = DateTime.SpecifyKind( request.OrderDateUtc, DateTimeKind.Utc );
        decimal shippingGross = VatReportHelpers.Round2( Math.Max( 0m, request.ShippingGrossAmount ) );
        bool isEuDestination = IsEuCountryCode( countryCode );
        Dictionary<string, decimal> supplyVatRates = await GetSupplyVatRatesAsync();

        Dictionary<decimal, decimal> grossByRate = new();
        Dictionary<decimal, List<VatReportRowItem>> itemsByRate = new();

        foreach (VatReportForeignRowItemCreateRequest item in items)
        {
            decimal lineGross = VatReportHelpers.Round2( item.UnitPrice * item.Quantity );
            if (lineGross <= 0m) continue;

            string productId = ShopifyIds.NormalizeProductId( item.ShopifyProductId.Trim() );
            string variantId = string.IsNullOrWhiteSpace( item.ShopifyVariantId )
                ? string.Empty
                : ShopifyIds.NormalizeVariantId( item.ShopifyVariantId.Trim() );
            string variantTitle = string.IsNullOrWhiteSpace( item.VariantTitle )
                ? VatReportHelpers.ExtractVariantTitleFromProductLineTitle( item.ProductTitle )
                : item.VariantTitle.Trim();
            (decimal classifiedRate, string classifiedReason) = ResolveVatRateForReportItem( productId, supplyVatRates );
            decimal assignedRate = !isEuDestination ? 0m : classifiedRate;
            string reason = !isEuDestination ? "non-eu-destination" : classifiedReason;

            if (!grossByRate.ContainsKey( assignedRate )) grossByRate[assignedRate] = 0m;
            if (!itemsByRate.ContainsKey( assignedRate )) itemsByRate[assignedRate] = new List<VatReportRowItem>();
            grossByRate[assignedRate] += lineGross;
            itemsByRate[assignedRate].Add( new VatReportRowItem
            {
                ShopifyProductId = productId,
                ShopifyVariantId = variantId,
                VariantTitle = variantTitle,
                ProductTitle = string.IsNullOrWhiteSpace( item.ProductTitle ) ? productId : item.ProductTitle.Trim(),
                ProductType = (item.ProductType ?? string.Empty).Trim(),
                Quantity = item.Quantity,
                UnitPrice = VatReportHelpers.Round2( item.UnitPrice ),
                GrossAmount = lineGross,
                AssignedVatRatePercent = assignedRate,
                AssignmentReason = reason
            } );
        }

        decimal totalGross = grossByRate.Values.Sum();
        if (totalGross <= 0m)
        {
            throw new InvalidOperationException( "Сума замовы павінна быць больш за 0." );
        }

        List<VatReportRow> createdRows = new();
        foreach ((decimal rate, decimal goodsGross) in grossByRate.OrderBy( x => x.Key ))
        {
            decimal shippingForRate = totalGross > 0m
                ? VatReportHelpers.Round2( shippingGross * (goodsGross / totalGross) )
                : 0m;
            createdRows.Add( BuildManualForeignRow(
                foreignReport.Id,
                shopifyOrderId,
                encodedOrderNumber,
                orderDateUtc,
                rate,
                goodsGross,
                shippingForRate,
                itemsByRate[rate]
            ) );
        }

        if (grossByRate.Count > 1 && shippingGross > 0m)
        {
            decimal assigned = createdRows.Sum( r => r.ShippingGrossAmount );
            decimal diff = VatReportHelpers.Round2( shippingGross - assigned );
            if (diff != 0m)
            {
                VatReportRow target = createdRows[^1];
                target.ShippingGrossAmount = VatReportHelpers.Round2( target.ShippingGrossAmount + diff );
                RecalculateForeignRowAmounts( target );
            }
        }

        _db.VatReportRows.AddRange( createdRows );
        await _db.SaveChangesAsync();

        List<(string ProductId, string VariantId, int Quantity)> saleLines = createdRows
            .SelectMany( r => r.Items )
            .Where( i => i.Quantity > 0 && !string.IsNullOrWhiteSpace( i.ShopifyProductId ) )
            .Select( i => (i.ShopifyProductId, i.ShopifyVariantId, i.Quantity) )
            .ToList();

        try
        {
            await ApplyManualSaleStockEffectsAsync(
                shopifyOrderId,
                orderNumber,
                orderDateUtc,
                saleLines );
        }
        catch
        {
            _db.VatReportRows.RemoveRange( createdRows );
            await _db.SaveChangesAsync();
            throw;
        }

        await RecalculateReportTotalsAsync( foreignReport.Id );
        return shopifyOrderId;
    }

    /// <summary>
    /// Decrease Shopify stock for each line and create SyncOnSale Odoo Wydanie.
    /// Rolls back Shopify + Wydanie on failure.
    /// </summary>
    private async Task ApplyManualSaleStockEffectsAsync(
        string syncOrderId,
        string note,
        DateTime soldAtUtc,
        IReadOnlyList<(string ProductId, string VariantId, int Quantity)> saleLines )
    {
        if (saleLines.Count == 0)
        {
            return;
        }

        ShopifySession shopifySession = ResolveShopifySessionForCashSale();
        Dictionary<string, int> deductByProduct = new( StringComparer.OrdinalIgnoreCase );
        foreach ((string productId, _, int quantity) in saleLines)
        {
            string normalized = ShopifyIds.NormalizeProductId( productId ).Trim();
            if (string.IsNullOrWhiteSpace( normalized ) || quantity <= 0)
            {
                continue;
            }

            deductByProduct[normalized] =
                deductByProduct.GetValueOrDefault( normalized ) - quantity;
        }

        try
        {
            if (deductByProduct.Count > 0)
            {
                await _shopifyInventory.ApplyInventoryDeltasByProductKeyAsync(
                    shopifySession.Shop,
                    shopifySession.AccessToken,
                    deductByProduct );
            }

            await _odooDeliverySync.CreateForManualSaleOrderAsync(
                syncOrderId,
                note,
                soldAtUtc,
                saleLines );
        }
        catch
        {
            try
            {
                await _odooDeliverySync.CancelForManualSaleOrderAsync( syncOrderId );
            }
            catch
            {
                // Best-effort.
            }

            if (deductByProduct.Count > 0)
            {
                try
                {
                    Dictionary<string, int> undo = deductByProduct.ToDictionary(
                        entry => entry.Key,
                        entry => -entry.Value,
                        StringComparer.OrdinalIgnoreCase );
                    await _shopifyInventory.ApplyInventoryDeltasByProductKeyAsync(
                        shopifySession.Shop,
                        shopifySession.AccessToken,
                        undo );
                }
                catch
                {
                    // Best-effort restore.
                }
            }

            throw;
        }
    }

    private async Task EnsureOdooWydanieForReportRowItemsAsync(
        string syncOrderId,
        string note,
        DateTime soldAtUtc,
        IEnumerable<VatReportRowItem> items )
    {
        List<(string ProductId, string VariantId, int Quantity)> lines = items
            .Where( i => i.Quantity > 0 && !string.IsNullOrWhiteSpace( i.ShopifyProductId ) )
            .Select( i => (i.ShopifyProductId, i.ShopifyVariantId, i.Quantity) )
            .ToList();
        if (lines.Count == 0)
        {
            return;
        }

        await _odooDeliverySync.CreateForManualSaleOrderAsync(
            syncOrderId,
            string.IsNullOrWhiteSpace( note ) ? syncOrderId : note,
            soldAtUtc,
            lines );
    }

    private async Task RecalculateReportTotalsAsync( int reportId )
        {
            decimal totalVat = await _db.VatReportRows
                .Where( x => x.VatReportId == reportId )
                .SumAsync( x => x.VatAmount );
            string[] orderIds = await _db.VatReportRows
                .Where( x => x.VatReportId == reportId && !string.IsNullOrWhiteSpace( x.ShopifyOrderId ) )
                .Select( x => x.ShopifyOrderId )
                .Distinct()
                .ToArrayAsync();

            VatReport? report = await _db.VatReports.FirstOrDefaultAsync( r => r.Id == reportId );
            if (report is null) return;

            report.Vat = VatReportHelpers.Round2( totalVat );
            report.VatToPay = report.Vat;
            report.ShopifyOrderIds = orderIds;
            await _db.SaveChangesAsync();
            await _financeSync.SyncPeriodForReportIdAsync( reportId );
        }

    private async Task<ResolvedExpensePayload> ResolveExpensePayloadAsync( VatReportExpenseCreateRequest request )
    {
        await ExpenseInvoiceTypeSeeder.EnsureDefaultAsync( _db );
        ExpenseInvoiceType? invoiceType = await _db.ExpenseInvoiceTypes
            .FirstOrDefaultAsync( x => x.Id == request.ExpenseInvoiceTypeId );
        if (invoiceType is null)
        {
            throw new InvalidOperationException( "Тып расходнай фактуры не знойдзены." );
        }

        bool isSupplierPayment = string.Equals(
            invoiceType.Name,
            ExpenseInvoiceTypeSeeder.SupplierPaymentDefaultName,
            StringComparison.Ordinal );

        // Supplier payments stay non-negative; other types (e.g. corrections) may be negative.
        if (isSupplierPayment
            && (request.GrossAmount < 0m || request.VatAmount < 0m || request.NetAmount < 0m))
        {
            throw new InvalidOperationException( "Сумы не могуць быць адмоўнымі." );
        }

        decimal gross;
        decimal vat;
        decimal net;
        int? supplierId = null;
        List<VatReportExpenseProductCreateRequest> productLines = new();
        if (isSupplierPayment)
        {
            productLines = (request.Products ?? new List<VatReportExpenseProductCreateRequest>())
                .Where( p => p.Quantity > 0 && !string.IsNullOrWhiteSpace( p.ShopifyProductId ) )
                .ToList();
            if (productLines.Count == 0)
            {
                throw new InvalidOperationException( "Дадайце хаця б адзін тавар з колькасцю." );
            }

            foreach (VatReportExpenseProductCreateRequest line in productLines)
            {
                if (line.UnitGrossPrice <= 0m)
                {
                    throw new InvalidOperationException(
                        $"Укажыце брута-цэну для «{line.ProductTitle}»."
                    );
                }
            }

            HashSet<string>? allowedProductIds = null;
            if (request.SupplierId.HasValue && request.SupplierId.Value > 0)
            {
                Supplier? supplier = await _db.Suppliers.FirstOrDefaultAsync( s => s.Id == request.SupplierId.Value );
                if (supplier is null)
                {
                    throw new InvalidOperationException( "Пастаўшчык не знойдзены." );
                }

                // Belonging is by product, not exact supply-line variant key: inventory/catalog
                // remaps legacy/empty variant IDs, so product+variant equality rejects valid lines.
                List<string> supplierProductIds = await _db.SupplyProducts
                    .AsNoTracking()
                    .Where( sp => sp.Supply.SupplierId == request.SupplierId.Value )
                    .Select( sp => sp.ShopifyProductId )
                    .ToListAsync();
                allowedProductIds = supplierProductIds
                    .Select( id => ShopifyIds.NormalizeProductId( id.Trim() ) )
                    .Where( id => !string.IsNullOrWhiteSpace( id ) )
                    .ToHashSet( StringComparer.OrdinalIgnoreCase );
                supplierId = supplier.Id;
            }

            foreach (VatReportExpenseProductCreateRequest line in productLines)
            {
                string normalizedProductId = ShopifyIds.NormalizeProductId( line.ShopifyProductId.Trim() );
                if (allowedProductIds is not null && !allowedProductIds.Contains( normalizedProductId ))
                {
                    throw new InvalidOperationException(
                        $"Тавар «{line.ProductTitle}» не належыць выбранаму пастаўшчыку."
                    );
                }
            }

            decimal productsGross = VatReportHelpers.Round2(
                productLines.Sum( line => line.Quantity * line.UnitGrossPrice ) );
            gross = VatReportHelpers.Round2( request.GrossAmount );
            if (gross < productsGross)
            {
                throw new InvalidOperationException(
                    $"Сума брута не можа быць менш за суму па таварах ({productsGross:0.00})."
                );
            }

            if (gross <= 0m)
            {
                throw new InvalidOperationException( "Увядзіце хаця б адну суму." );
            }

            decimal vatFromRequest = VatReportHelpers.Round2( request.VatAmount );
            (gross, vat, net) = VatReportHelpers.FinalizeSupplierPaymentAmounts( gross, vatFromRequest );
        }
        else
        {
            gross = VatReportHelpers.Round2( request.GrossAmount );
            vat = VatReportHelpers.Round2( request.VatAmount );
            net = VatReportHelpers.Round2( request.NetAmount );
            if (gross == 0m && vat == 0m && net == 0m)
            {
                throw new InvalidOperationException( "Увядзіце хаця б адну суму." );
            }
        }

        DateTime expenseDate = request.ExpenseDateUtc == default
            ? DateTime.UtcNow
            : DateTime.SpecifyKind( request.ExpenseDateUtc, DateTimeKind.Utc );

        return new ResolvedExpensePayload(
            invoiceType,
            gross,
            vat,
            net,
            expenseDate,
            string.IsNullOrWhiteSpace( request.Comment ) ? null : request.Comment.Trim(),
            string.IsNullOrWhiteSpace( request.InvoiceNumber ) ? string.Empty : request.InvoiceNumber.Trim(),
            request.IsPaid,
            request.IsByProsvet,
            request.IncludeVatInTotal,
            supplierId,
            productLines
        );
    }

    private static VatReportExpenseProduct CreateExpenseProduct( VatReportExpenseProductCreateRequest line ) =>
        new()
        {
            ShopifyProductId = ShopifyIds.NormalizeGid(
                line.ShopifyProductId.Trim(),
                "gid://shopify/Product/"
            ).Trim(),
            ShopifyVariantId = string.IsNullOrWhiteSpace( line.ShopifyVariantId )
                ? string.Empty
                : ShopifyIds.NormalizeVariantId( line.ShopifyVariantId.Trim() ),
            ProductTitle = string.IsNullOrWhiteSpace( line.ProductTitle )
                ? line.ShopifyProductId.Trim()
                : line.ProductTitle.Trim(),
            Quantity = line.Quantity,
            UnitGrossPrice = VatReportHelpers.Round2( line.UnitGrossPrice )
        };

    private async Task<VatReport> ResolveOrCreateForeignReportAsync( int year, int month )
    {
        VatReport? targetReport = await _db.VatReports.FirstOrDefaultAsync( r =>
            r.PeriodYear == year &&
            r.PeriodMonth == month &&
            r.Type == VatReportType.Foreign
        );
        if (targetReport is not null)
        {
            return targetReport;
        }

        targetReport = new VatReport
        {
            PeriodYear = year,
            PeriodMonth = month,
            Type = VatReportType.Foreign,
            Name = VatReportHelpers.BuildReportName( VatReportType.Foreign, year, month ),
            Document = null,
            Vat = 0m,
            VatCredit = 0m,
            VatToPay = 0m,
            Documents = [],
            ShopifyOrderIds = [],
            CreatedAtUtc = DateTime.UtcNow
        };
        _db.VatReports.Add( targetReport );
        await _db.SaveChangesAsync();
        return targetReport;
    }

    private static VatReportRow BuildManualForeignRow(
        int reportId,
        string shopifyOrderId,
        string encodedOrderNumber,
        DateTime orderDateUtc,
        decimal vatRatePercent,
        decimal goodsGross,
        decimal shippingGross,
        List<VatReportRowItem> items )
    {
        decimal gross = VatReportHelpers.Round2( goodsGross + shippingGross );
        decimal rate = vatRatePercent / 100m;
        decimal vat = VatReportHelpers.Round2( gross * rate / (1m + rate) );
        decimal net = VatReportHelpers.Round2( gross - vat );
        decimal netShipping = VatReportHelpers.Round2( shippingGross / (1m + rate) );

        return new VatReportRow
        {
            VatReportId = reportId,
            ShopifyOrderId = shopifyOrderId,
            OrderNumber = encodedOrderNumber,
            OrderDateUtc = orderDateUtc,
            VatRatePercent = vatRatePercent,
            GrossAmount = gross,
            VatAmount = vat,
            NetAmount = net,
            ShippingGrossAmount = VatReportHelpers.Round2( shippingGross ),
            ShippingNetAmount = netShipping,
            Items = items
        };
    }

    private static void RecalculateForeignRowAmounts( VatReportRow row )
    {
        decimal rate = row.VatRatePercent / 100m;
        row.ShippingNetAmount = VatReportHelpers.Round2( row.ShippingGrossAmount / (1m + rate) );
        row.GrossAmount = VatReportHelpers.Round2( row.GrossAmount );
        row.VatAmount = VatReportHelpers.Round2( row.GrossAmount * rate / (1m + rate) );
        row.NetAmount = VatReportHelpers.Round2( row.GrossAmount - row.VatAmount );
    }

    private async Task<Dictionary<string, decimal>> GetSupplyVatRatesAsync()
    {
        var rows = await _db.SupplyProducts
            .AsNoTracking()
            .Where( p => !string.IsNullOrWhiteSpace( p.ShopifyProductId ) )
            .Select( p => new
            {
                ProductId = p.ShopifyProductId,
                VatRate = p.VatRatePercent,
                Date = p.Supply.Date,
                p.SupplyId,
                RowId = p.Id
            } )
            .ToListAsync();

        Dictionary<string, decimal> rates = rows
            .GroupBy(
                x => ShopifyIds.NormalizeGid( x.ProductId, "gid://shopify/Product/" ).Trim(),
                StringComparer.OrdinalIgnoreCase
            )
            .Where( g => !string.IsNullOrWhiteSpace( g.Key ) )
            .ToDictionary(
                g => g.Key,
                g => g
                    .OrderByDescending( x => x.Date )
                    .ThenByDescending( x => x.SupplyId )
                    .ThenByDescending( x => x.RowId )
                    .First().VatRate,
                StringComparer.OrdinalIgnoreCase
            );

        List<ProductVatRate> overrides = await _db.ProductVatRates
            .AsNoTracking()
            .ToListAsync();
        foreach (ProductVatRate row in overrides)
        {
            string productId = ShopifyIds.NormalizeGid( row.ShopifyProductId, "gid://shopify/Product/" ).Trim();
            if (string.IsNullOrWhiteSpace( productId ))
            {
                continue;
            }

            rates[productId] = row.VatRatePercent == 5m ? 5m : 23m;
        }

        return rates;
    }

    private static (decimal rate, string reason) ResolveVatRateForReportItem(
        string shopifyProductId,
        IReadOnlyDictionary<string, decimal> supplyVatRates )
    {
        string normalizedId = ShopifyIds.NormalizeGid( shopifyProductId, "gid://shopify/Product/" ).Trim();
        if (!string.IsNullOrWhiteSpace( normalizedId ) &&
            supplyVatRates.TryGetValue( normalizedId, out decimal configuredRate ))
        {
            return (configuredRate, "supply-vat-rate");
        }

        return (23m, "default-supply-rate");
    }

    private static bool IsEuCountryCode( string? countryCode )
    {
        if (string.IsNullOrWhiteSpace( countryCode )) return false;
        return countryCode.Trim().ToUpperInvariant() switch
        {
            "AT" or "BE" or "BG" or "HR" or "CY" or "CZ" or "DK" or "EE" or "FI" or "FR" or "DE" or "GR" or "HU" or "IE" or
            "IT" or "LV" or "LT" or "LU" or "MT" or "NL" or "PL" or "PT" or "RO" or "SK" or "SI" or "ES" or "SE" => true,
            _ => false
        };
    }

    private static string AppendCountryToAddressIfNeeded( string address, string countryCode )
    {
        if (string.IsNullOrWhiteSpace( countryCode )) return address;
        string countryName = CountryCodeToEnglishName( countryCode ) ?? countryCode;
        if (address.Contains( countryName, StringComparison.OrdinalIgnoreCase )) return address;
        return $"{address.TrimEnd().TrimEnd( ',' )}, {countryName}";
    }

    private static string? CountryCodeToEnglishName( string countryCode ) =>
        countryCode.Trim().ToUpperInvariant() switch
        {
            "PL" => "Poland",
            "AT" => "Austria",
            "DE" => "Germany",
            "NL" => "Netherlands",
            "BE" => "Belgium",
            "LT" => "Lithuania",
            "LV" => "Latvia",
            "EE" => "Estonia",
            "CZ" => "Czechia",
            "SK" => "Slovakia",
            "HU" => "Hungary",
            "RO" => "Romania",
            "BG" => "Bulgaria",
            "HR" => "Croatia",
            "SI" => "Slovenia",
            "FR" => "France",
            "IT" => "Italy",
            "ES" => "Spain",
            "PT" => "Portugal",
            "SE" => "Sweden",
            "NO" => "Norway",
            "DK" => "Denmark",
            "FI" => "Finland",
            "IE" => "Ireland",
            "GB" => "United Kingdom",
            "US" => "United States",
            "CA" => "Canada",
            "CH" => "Switzerland",
            "UA" => "Ukraine",
            "BY" => "Belarus",
            "GR" => "Greece",
            _ => null
        };

    private sealed record ResolvedExpensePayload(
        ExpenseInvoiceType InvoiceType,
        decimal Gross,
        decimal Vat,
        decimal Net,
        DateTime ExpenseDateUtc,
        string? Comment,
        string InvoiceNumber,
        bool IsPaid,
        bool IsByProsvet,
        bool IncludeVatInTotal,
        int? SupplierId,
        List<VatReportExpenseProductCreateRequest> ProductLines );
}
