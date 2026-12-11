using System.Globalization;
using System.Text.Json;

namespace backend.Services.Odoo;

/// <summary>
/// Reads completed Odoo outgoing warehouse pickings (WH/OUT/…) that are not
/// Kirma.sh SyncOnSale Wydanie — e.g. wholesale to other bookstores.
/// </summary>
public sealed class OdooOutgoingDeliveryReader
{
    private readonly OdooJsonRpcClient _client;
    private readonly OdooAuthService _auth;
    private readonly IConfiguration _config;
    private readonly ILogger<OdooOutgoingDeliveryReader> _logger;

    public OdooOutgoingDeliveryReader(
        OdooJsonRpcClient client,
        OdooAuthService auth,
        IConfiguration config,
        ILogger<OdooOutgoingDeliveryReader> logger )
    {
        _client = client;
        _auth = auth;
        _config = config;
        _logger = logger;
    }

    public sealed record OutMoveLine(
        int MoveId,
        int PickingId,
        string PickingName,
        string? PartnerName,
        int ProductId,
        decimal Quantity,
        DateTime DoneAtUtc );

    public bool IsConfigured
    {
        get
        {
            string login = (_config["Odoo:SyncLogin"] ?? string.Empty).Trim();
            string password = _config["Odoo:SyncPassword"] ?? string.Empty;
            string baseUrl = (_config["Odoo:BaseUrl"] ?? string.Empty).Trim();
            return !string.IsNullOrWhiteSpace( login )
                   && !string.IsNullOrWhiteSpace( password )
                   && !string.IsNullOrWhiteSpace( baseUrl );
        }
    }

    public async Task<List<OutMoveLine>> FetchDoneOutMovesSinceAsync(
        DateTime sinceUtc,
        IReadOnlySet<int> excludePickingIds,
        CancellationToken cancellationToken = default )
    {
        if (!IsConfigured)
        {
            throw new InvalidOperationException( "Odoo sync credentials are not configured." );
        }

        string login = _config["Odoo:SyncLogin"]!.Trim();
        string password = _config["Odoo:SyncPassword"]!;
        OdooSession session = await _auth.AuthenticateAsync( login, password );

        DateTime since = sinceUtc.AddHours( -1 );
        string sinceStr = since.ToString( "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture );

        List<(int MoveId, int PickingId, string? Reference, int ProductId, decimal Qty, DateTime DoneAt)>
            rawMoves = new();

        const int movePageSize = 2000;
        for (int offset = 0; ; offset += movePageSize)
        {
            JsonElement moves = await _client.CallKwAsync(
                session,
                "stock.move",
                "search_read",
                [
                    new object[]
                    {
                        new object[] { "state", "=", "done" },
                        new object[] { "date", ">=", sinceStr },
                        new object[] { "reference", "=like", "WH/OUT/%" },
                    }
                ],
                new Dictionary<string, object?>
                {
                    ["fields"] = new[]
                    {
                        "id", "reference", "date", "product_id", "quantity", "picking_id"
                    },
                    ["limit"] = movePageSize,
                    ["offset"] = offset,
                    ["order"] = "date asc, id asc",
                },
                cancellationToken );

            if (moves.ValueKind != JsonValueKind.Array || moves.GetArrayLength() == 0)
            {
                break;
            }

            foreach (JsonElement move in moves.EnumerateArray())
            {
                int moveId = ReadInt( move, "id" );
                int productId = ReadMany2OneId( move, "product_id" );
                int pickingId = ReadMany2OneId( move, "picking_id" );
                decimal qty = ReadDecimal( move, "quantity" );
                string? reference = ReadString( move, "reference" );
                DateTime doneAt = ReadDateTimeUtc( move, "date" );
                if (moveId <= 0
                    || productId <= 0
                    || pickingId <= 0
                    || qty <= 0
                    || string.IsNullOrWhiteSpace( reference )
                    || !reference.StartsWith( "WH/OUT/", StringComparison.OrdinalIgnoreCase ))
                {
                    continue;
                }

                if (excludePickingIds.Contains( pickingId ))
                {
                    continue;
                }

                rawMoves.Add( (moveId, pickingId, reference, productId, qty, doneAt) );
            }

            if (moves.GetArrayLength() < movePageSize)
            {
                break;
            }
        }

        if (rawMoves.Count == 0)
        {
            return [];
        }

        HashSet<int> pickingIds = rawMoves.Select( x => x.PickingId ).ToHashSet();
        Dictionary<int, (string Name, string? PartnerName)> pickingMeta =
            await LoadPickingMetaAsync( session, pickingIds, cancellationToken );

        string kirmaPartner = (_config["Odoo:KirmaPartnerName"] ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace( kirmaPartner ))
        {
            kirmaPartner = OdooStockDeliveryService.DefaultPartnerName;
        }

        List<OutMoveLine> result = new();
        foreach ((int moveId, int pickingId, string? reference, int productId, decimal qty, DateTime doneAt)
                 in rawMoves)
        {
            if (!pickingMeta.TryGetValue( pickingId, out (string Name, string? PartnerName) meta ))
            {
                meta = (reference ?? $"WH/OUT/{pickingId}", null);
            }

            if (IsKirmaPartner( meta.PartnerName, kirmaPartner ))
            {
                continue;
            }

            result.Add( new OutMoveLine(
                moveId,
                pickingId,
                meta.Name,
                meta.PartnerName,
                productId,
                qty,
                doneAt ) );
        }

        _logger.LogDebug(
            "Odoo WH/OUT reader: {Raw} moves since {Since}, {Kept} after excluding Kirma/synced pickings.",
            rawMoves.Count,
            sinceStr,
            result.Count );

        return result;
    }

    private async Task<Dictionary<int, (string Name, string? PartnerName)>> LoadPickingMetaAsync(
        OdooSession session,
        HashSet<int> pickingIds,
        CancellationToken cancellationToken )
    {
        Dictionary<int, (string Name, string? PartnerName)> result = new();
        if (pickingIds.Count == 0)
        {
            return result;
        }

        List<int> ids = pickingIds.ToList();
        const int page = 200;
        for (int offset = 0; offset < ids.Count; offset += page)
        {
            int[] chunk = ids.Skip( offset ).Take( page ).ToArray();
            JsonElement pickings = await _client.CallKwAsync(
                session,
                "stock.picking",
                "read",
                [chunk],
                new Dictionary<string, object?>
                {
                    ["fields"] = new[] { "id", "name", "partner_id" },
                },
                cancellationToken );

            if (pickings.ValueKind != JsonValueKind.Array)
            {
                continue;
            }

            foreach (JsonElement picking in pickings.EnumerateArray())
            {
                int id = ReadInt( picking, "id" );
                if (id <= 0)
                {
                    continue;
                }

                string? name = ReadString( picking, "name" ) ?? $"picking:{id}";
                string? partnerName = ReadMany2OneName( picking, "partner_id" );
                result[id] = (name, partnerName);
            }
        }

        return result;
    }

    private static bool IsKirmaPartner( string? partnerName, string kirmaPartnerName )
    {
        string partner = (partnerName ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace( partner ))
        {
            return false;
        }

        if (partner.Equals( kirmaPartnerName, StringComparison.OrdinalIgnoreCase ))
        {
            return true;
        }

        // Same aliases as OdooProductService company ownership checks.
        return partner.Contains( "Kirma.sh", StringComparison.OrdinalIgnoreCase )
               || partner.Contains( "kirmash", StringComparison.OrdinalIgnoreCase );
    }

    private static int ReadInt( JsonElement row, string property )
    {
        if (!row.TryGetProperty( property, out JsonElement value ))
        {
            return 0;
        }

        return value.ValueKind switch
        {
            JsonValueKind.Number => value.TryGetInt32( out int i ) ? i : 0,
            JsonValueKind.String => int.TryParse( value.GetString(), out int parsed ) ? parsed : 0,
            _ => 0
        };
    }

    private static int ReadMany2OneId( JsonElement row, string property )
    {
        if (!row.TryGetProperty( property, out JsonElement value ))
        {
            return 0;
        }

        if (value.ValueKind is JsonValueKind.False or JsonValueKind.Null)
        {
            return 0;
        }

        if (value.ValueKind == JsonValueKind.Number)
        {
            return value.TryGetInt32( out int id ) ? id : 0;
        }

        if (value.ValueKind == JsonValueKind.Array && value.GetArrayLength() >= 1)
        {
            JsonElement idEl = value[0];
            if (idEl.ValueKind == JsonValueKind.Number && idEl.TryGetInt32( out int id ))
            {
                return id;
            }
        }

        return 0;
    }

    private static string? ReadMany2OneName( JsonElement row, string property )
    {
        if (!row.TryGetProperty( property, out JsonElement value ))
        {
            return null;
        }

        if (value.ValueKind is JsonValueKind.False or JsonValueKind.Null)
        {
            return null;
        }

        if (value.ValueKind == JsonValueKind.Array && value.GetArrayLength() >= 2
            && value[1].ValueKind == JsonValueKind.String)
        {
            string? name = value[1].GetString()?.Trim();
            return string.IsNullOrWhiteSpace( name ) ? null : name;
        }

        return null;
    }

    private static decimal ReadDecimal( JsonElement row, string property )
    {
        if (!row.TryGetProperty( property, out JsonElement value ))
        {
            return 0m;
        }

        return value.ValueKind switch
        {
            JsonValueKind.Number => value.TryGetDecimal( out decimal d ) ? d : 0m,
            JsonValueKind.String => decimal.TryParse(
                value.GetString(),
                NumberStyles.Any,
                CultureInfo.InvariantCulture,
                out decimal parsed )
                ? parsed
                : 0m,
            _ => 0m
        };
    }

    private static string? ReadString( JsonElement row, string property )
    {
        if (!row.TryGetProperty( property, out JsonElement value )
            || value.ValueKind != JsonValueKind.String)
        {
            return null;
        }

        string? text = value.GetString()?.Trim();
        return string.IsNullOrWhiteSpace( text ) ? null : text;
    }

    private static DateTime ReadDateTimeUtc( JsonElement row, string property )
    {
        string? raw = ReadString( row, property );
        if (string.IsNullOrWhiteSpace( raw ))
        {
            return DateTime.UtcNow;
        }

        if (DateTime.TryParse(
                raw,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                out DateTime dt ))
        {
            return DateTime.SpecifyKind( dt, DateTimeKind.Utc );
        }

        return DateTime.UtcNow;
    }
}
