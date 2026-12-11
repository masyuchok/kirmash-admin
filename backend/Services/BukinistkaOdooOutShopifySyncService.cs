using backend.Data;
using backend.Models;
using backend.Services.Odoo;
using backend.Services.Shopify;
using Microsoft.EntityFrameworkCore;

namespace backend.Services;

/// <summary>
/// Non-Kirma Odoo WH/OUT (wholesale / other partners) against SyncOnSale consignment
/// → Shopify −qty + history row in <see cref="KirmaBukinistkaPosSale"/> (shown as Букіністка).
/// </summary>
public sealed class BukinistkaOdooOutShopifySyncService
{
    public const string OutOrderNamePrefix = "WH/OUT/";

    private readonly AppDbContext _db;
    private readonly OdooOutgoingDeliveryReader _outReader;
    private readonly ShopifyInventoryService _inventory;
    private readonly KirmaBukinistkaOfferService _offers;
    private readonly IConfiguration _config;
    private readonly ILogger<BukinistkaOdooOutShopifySyncService> _logger;

    public BukinistkaOdooOutShopifySyncService(
        AppDbContext db,
        OdooOutgoingDeliveryReader outReader,
        ShopifyInventoryService inventory,
        KirmaBukinistkaOfferService offers,
        IConfiguration config,
        ILogger<BukinistkaOdooOutShopifySyncService> logger )
    {
        _db = db;
        _outReader = outReader;
        _inventory = inventory;
        _offers = offers;
        _config = config;
        _logger = logger;
    }

    public async Task<KirmaBukinistkaPosSyncResultDto> SyncAsync(
        CancellationToken cancellationToken = default )
    {
        DateTime now = DateTime.UtcNow;
        string shop = (_config["Shopify:Shop"] ?? string.Empty).Trim();
        string accessToken = (_config["Shopify:AccessToken"] ?? string.Empty).Trim();

        if (string.IsNullOrWhiteSpace( shop ) || string.IsNullOrWhiteSpace( accessToken ))
        {
            return new KirmaBukinistkaPosSyncResultDto
            {
                Skipped = true,
                SkipReason = "Shopify Shop/AccessToken не наладжаныя ў канфігу.",
                SyncedAtUtc = now,
            };
        }

        if (!_outReader.IsConfigured)
        {
            return new KirmaBukinistkaPosSyncResultDto
            {
                Skipped = true,
                SkipReason = "Odoo SyncLogin/SyncPassword не наладжаныя ў канфігу.",
                SyncedAtUtc = now,
            };
        }

        int lookbackDays = 30;
        if (int.TryParse( _config["Odoo:PosSyncLookbackDays"], out int configuredLookback ))
        {
            lookbackDays = Math.Clamp( configuredLookback, 1, 180 );
        }

        DateTime since = now.AddDays( -lookbackDays );

        // Kirma.sh Wydanie already tracked by Shopify→Odoo delivery sync — never double-count.
        HashSet<int> kirmaWydaniePickingIds = await _db.KirmaBukinistkaShopifyDeliverySyncs
            .AsNoTracking()
            .Where( x => !x.IsCancelled && x.OdooPickingId > 0 )
            .Select( x => x.OdooPickingId )
            .Distinct()
            .ToHashSetAsync( cancellationToken );

        List<OdooOutgoingDeliveryReader.OutMoveLine> moves =
            await _outReader.FetchDoneOutMovesSinceAsync(
                since,
                kirmaWydaniePickingIds,
                cancellationToken );

        // Idempotency: OUT moves use negative stock.move ids (same namespace as WH/POS fallback).
        HashSet<int> alreadyProcessedMoveLineIds = await _db.KirmaBukinistkaPosSales
            .AsNoTracking()
            .Where( x => x.OdooPosOrderLineId < 0 )
            .Select( x => x.OdooPosOrderLineId )
            .Distinct()
            .ToHashSetAsync( cancellationToken );

        List<KirmaBukinistkaOffer> acceptedOffers = await _db.KirmaBukinistkaOffers
            .Where( x =>
                x.Status == KirmaBukinistkaOfferStatuses.Accepted
                && x.OdooProductId != null
                && x.OdooProductId > 0 )
            .OrderBy( x => x.AcceptedAtUtc ?? x.CreatedAtUtc )
            .ThenBy( x => x.Id )
            .ToListAsync( cancellationToken );

        HashSet<int> pendingBukToKirmaOdooIds = await _db.KirmaBukinistkaOffers
            .AsNoTracking()
            .Where( x =>
                x.Status == KirmaBukinistkaOfferStatuses.Pending
                && x.Quantity > 0
                && x.Direction == KirmaBukinistkaOfferDirections.BukinistkaToKirma
                && x.OdooProductId != null
                && x.OdooProductId > 0 )
            .Select( x => x.OdooProductId!.Value )
            .Distinct()
            .ToHashSetAsync( cancellationToken );

        Dictionary<int, int> soldByOfferId = await _db.KirmaBukinistkaPosSales
            .AsNoTracking()
            .Where( x => x.OfferId != null && !x.IsOwnStock && !x.IsReversed && !x.IsReturn )
            .GroupBy( x => x.OfferId!.Value )
            .Select( g => new { OfferId = g.Key, Qty = g.Sum( x => x.Quantity ) } )
            .ToDictionaryAsync( x => x.OfferId, x => x.Qty, cancellationToken );

        Dictionary<int, int> wydanieByOfferId = await _db.KirmaBukinistkaShopifyDeliverySyncs
            .AsNoTracking()
            .Where( x => !x.IsCancelled )
            .GroupBy( x => x.OfferId )
            .Select( g => new { OfferId = g.Key, Qty = g.Sum( x => x.Quantity ) } )
            .ToDictionaryAsync( x => x.OfferId, x => x.Qty, cancellationToken );

        Dictionary<int, Queue<OfferBucket>> sharedBukToKirmaByProduct = new();
        Dictionary<int, Queue<OfferBucket>> consignmentAfterOwnByProduct = new();
        Dictionary<int, KirmaBukinistkaOffer> overflowOfferByProduct = new();

        foreach (KirmaBukinistkaOffer offer in acceptedOffers)
        {
            int odooProductId = offer.OdooProductId!.Value;
            int alreadySold =
                soldByOfferId.GetValueOrDefault( offer.Id )
                + wydanieByOfferId.GetValueOrDefault( offer.Id );
            int remaining = offer.Quantity - alreadySold;

            // Latest SyncOnSale Buk→Kirma offer is the overflow target when OUT
            // overshoots remaining (late backfill / wholesale after POS+Wydanie).
            if (IsOrdinaryBukToKirma( offer ) && offer.SyncOnSale)
            {
                overflowOfferByProduct[odooProductId] = offer;
            }

            if (remaining <= 0)
            {
                continue;
            }

            Dictionary<int, Queue<OfferBucket>> target = IsOrdinaryBukToKirma( offer )
                ? sharedBukToKirmaByProduct
                : consignmentAfterOwnByProduct;

            if (!target.TryGetValue( odooProductId, out Queue<OfferBucket>? queue ))
            {
                queue = new Queue<OfferBucket>();
                target[odooProductId] = queue;
            }

            queue.Enqueue( new OfferBucket( offer, remaining ) );
        }

        int linesProcessed = 0;
        int unitsSynced = 0;
        Dictionary<string, int> shopifyDeltas = new( StringComparer.Ordinal );
        List<KirmaBukinistkaPosSale> created = new();

        foreach (OdooOutgoingDeliveryReader.OutMoveLine move in moves)
        {
            int lineId = -move.MoveId;
            if (alreadyProcessedMoveLineIds.Contains( lineId ))
            {
                continue;
            }

            int lineQty = (int)Math.Floor( move.Quantity );
            if (lineQty <= 0)
            {
                continue;
            }

            bool hasShared = sharedBukToKirmaByProduct.TryGetValue(
                                 move.ProductId,
                                 out Queue<OfferBucket>? sharedQueue )
                             && sharedQueue is not null
                             && sharedQueue.Count > 0;
            bool hasConsignment = consignmentAfterOwnByProduct.TryGetValue(
                                      move.ProductId,
                                      out Queue<OfferBucket>? consignmentQueue )
                                  && consignmentQueue is not null
                                  && consignmentQueue.Count > 0;
            bool hasPending = pendingBukToKirmaOdooIds.Contains( move.ProductId );
            bool hasOverflow = overflowOfferByProduct.ContainsKey( move.ProductId );
            if (!hasShared && !hasConsignment && !hasPending && !hasOverflow)
            {
                continue;
            }

            string orderName = BuildOutOrderName( move.PickingName, move.PartnerName );
            var syntheticLine = new SyntheticLine(
                move.PickingId,
                lineId,
                orderName,
                move.ProductId,
                move.DoneAtUtc );

            int toAllocate = lineQty;
            List<KirmaBukinistkaPosSale> createdForLine = new();

            toAllocate = AllocateToOfferBuckets(
                syntheticLine,
                sharedQueue,
                toAllocate,
                now,
                createdForLine,
                shopifyDeltas,
                ref unitsSynced );

            toAllocate = AllocateToOfferBuckets(
                syntheticLine,
                consignmentQueue,
                toAllocate,
                now,
                createdForLine,
                shopifyDeltas,
                ref unitsSynced );

            if (toAllocate > 0 && hasPending)
            {
                int pendingShrunk = await _offers.ShrinkPendingBukToKirmaForPosSaleAsync(
                    lineId,
                    move.ProductId,
                    toAllocate,
                    now,
                    cancellationToken );
                toAllocate -= pendingShrunk;
            }

            // Force leftover onto latest SyncOnSale Buk→Kirma so Shopify tracks
            // physical OUT that ate consignment after remaining hit zero.
            if (toAllocate > 0
                && overflowOfferByProduct.TryGetValue(
                    move.ProductId,
                    out KirmaBukinistkaOffer? overflowOffer )
                && overflowOffer is not null)
            {
                createdForLine.Add( new KirmaBukinistkaPosSale
                {
                    OdooPosOrderId = syntheticLine.OrderId,
                    OdooPosOrderLineId = syntheticLine.LineId,
                    OdooPosOrderName = syntheticLine.OrderName,
                    OfferId = overflowOffer.Id,
                    OdooProductId = move.ProductId,
                    ShopifyProductId = overflowOffer.ShopifyProductId,
                    ShopifyVariantId = overflowOffer.ShopifyVariantId ?? string.Empty,
                    Quantity = toAllocate,
                    ProductName = string.IsNullOrWhiteSpace( overflowOffer.ProductName )
                        ? $"Odoo #{move.ProductId}"
                        : overflowOffer.ProductName,
                    IsOwnStock = false,
                    SoldAtUtc = move.DoneAtUtc,
                    CreatedAtUtc = now,
                } );

                string shopifyKey = BuildShopifyInventoryKey(
                    overflowOffer.ShopifyProductId,
                    overflowOffer.ShopifyVariantId );
                shopifyDeltas[shopifyKey] =
                    shopifyDeltas.GetValueOrDefault( shopifyKey ) - toAllocate;
                unitsSynced += toAllocate;
                toAllocate = 0;
            }

            if (createdForLine.Count == 0)
            {
                continue;
            }

            // One DB row per move: if AllocateToOfferBuckets split across offers,
            // keep separate rows but same LineId is OK only once — split needs unique
            // line ids. Collapse is rare for books (qty usually fits one offer).
            // When split: use lineId for first row, and derive extras.
            if (createdForLine.Count > 1)
            {
                for (int i = 1; i < createdForLine.Count; i++)
                {
                    // Keep idempotency key unique per slice while staying negative.
                    createdForLine[i].OdooPosOrderLineId = lineId - (i * 1_000_000_000);
                }
            }

            created.AddRange( createdForLine );
            alreadyProcessedMoveLineIds.Add( lineId );
            linesProcessed++;
        }

        if (created.Count > 0)
        {
            _db.KirmaBukinistkaPosSales.AddRange( created );
        }

        if (shopifyDeltas.Count > 0)
        {
            try
            {
                await _inventory.ApplyInventoryDeltasByProductKeyAsync(
                    shop,
                    accessToken,
                    shopifyDeltas );
            }
            catch (Exception ex)
            {
                _logger.LogError( ex, "Shopify inventory apply failed for Odoo WH/OUT sync." );
                throw;
            }
        }

        if (created.Count > 0 || shopifyDeltas.Count > 0)
        {
            await _db.SaveChangesAsync( cancellationToken );
        }

        return new KirmaBukinistkaPosSyncResultDto
        {
            Skipped = false,
            OrdersScanned = moves.Select( m => m.PickingId ).Distinct().Count(),
            LinesProcessed = linesProcessed,
            UnitsSynced = unitsSynced,
            SyncedAtUtc = now,
        };
    }

    private static string BuildOutOrderName( string pickingName, string? partnerName )
    {
        string name = (pickingName ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace( name ))
        {
            name = "WH/OUT";
        }

        string partner = (partnerName ?? string.Empty).Trim();
        return string.IsNullOrWhiteSpace( partner ) ? name : $"{name} · {partner}";
    }

    private static bool IsOrdinaryBukToKirma( KirmaBukinistkaOffer offer ) =>
        string.Equals(
            offer.Direction,
            KirmaBukinistkaOfferDirections.BukinistkaToKirma,
            StringComparison.OrdinalIgnoreCase )
        && !offer.IsAssignment;

    private static int AllocateToOfferBuckets(
        SyntheticLine line,
        Queue<OfferBucket>? queue,
        int toAllocate,
        DateTime now,
        List<KirmaBukinistkaPosSale> createdForLine,
        Dictionary<string, int> shopifyDeltas,
        ref int unitsSynced )
    {
        while (toAllocate > 0 && queue is not null && queue.Count > 0)
        {
            OfferBucket bucket = queue.Peek();
            DateTime availableAt = bucket.Offer.AcceptedAtUtc ?? bucket.Offer.CreatedAtUtc;
            if (line.SoldAtUtc < availableAt.AddHours( -4 ))
            {
                break;
            }

            int take = Math.Min( toAllocate, bucket.Remaining );
            if (take <= 0)
            {
                queue.Dequeue();
                continue;
            }

            KirmaBukinistkaOffer offer = bucket.Offer;
            createdForLine.Add( new KirmaBukinistkaPosSale
            {
                OdooPosOrderId = line.OrderId,
                OdooPosOrderLineId = line.LineId,
                OdooPosOrderName = line.OrderName,
                OfferId = offer.Id,
                OdooProductId = line.ProductId,
                ShopifyProductId = offer.ShopifyProductId,
                ShopifyVariantId = offer.ShopifyVariantId ?? string.Empty,
                Quantity = take,
                ProductName = string.IsNullOrWhiteSpace( offer.ProductName )
                    ? $"Odoo #{line.ProductId}"
                    : offer.ProductName,
                IsOwnStock = false,
                SoldAtUtc = line.SoldAtUtc,
                CreatedAtUtc = now,
            } );

            string shopifyKey = BuildShopifyInventoryKey(
                offer.ShopifyProductId,
                offer.ShopifyVariantId );
            shopifyDeltas[shopifyKey] = shopifyDeltas.GetValueOrDefault( shopifyKey ) - take;

            bucket.Remaining -= take;
            toAllocate -= take;
            unitsSynced += take;
            if (bucket.Remaining <= 0)
            {
                queue.Dequeue();
            }
        }

        return toAllocate;
    }

    private static string BuildShopifyInventoryKey( string productId, string? variantId )
    {
        string product = (productId ?? string.Empty).Trim();
        string variant = (variantId ?? string.Empty).Trim();
        return string.IsNullOrWhiteSpace( variant ) ? product : $"{product}::{variant}";
    }

    private sealed class OfferBucket
    {
        public OfferBucket( KirmaBukinistkaOffer offer, int remaining )
        {
            Offer = offer;
            Remaining = remaining;
        }

        public KirmaBukinistkaOffer Offer { get; }
        public int Remaining { get; set; }
    }

    private sealed record SyntheticLine(
        int OrderId,
        int LineId,
        string OrderName,
        int ProductId,
        DateTime SoldAtUtc );
}
