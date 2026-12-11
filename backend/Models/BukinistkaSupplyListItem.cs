namespace backend.Models;

public sealed class BukinistkaSupplyListItem
{
    public string Id { get; set; } = string.Empty;
    public int SupplyId { get; set; }
    public int SupplyLineId { get; set; }
    /// <summary>ToKirma = Buk→Kirma, FromKirma = Kirma→Buk.</summary>
    public string Direction { get; set; } = "ToKirma";
    /// <summary>kirmaSupply — line from a Kirma supply document.</summary>
    public string Source { get; set; } = string.Empty;
    public string OccurredAtUtc { get; set; } = string.Empty;
    public string ProductName { get; set; } = string.Empty;
    public string ProductAuthor { get; set; } = string.Empty;
    public string? MainImageUrl { get; set; }
    public int Quantity { get; set; }
    public decimal? UnitCost { get; set; }
    public string? Note { get; set; }
    /// <summary>Units sold (Odoo POS, Kirma consignment) after this FromKirma supply.</summary>
    public int SoldQty { get; set; }
    /// <summary>Units settled with Kirma (not wired yet — remains 0).</summary>
    public int PaidQty { get; set; }
    /// <summary>SoldQty − PaidQty; &gt; 0 means unpaid to Kirma.</summary>
    public int QuantityToPay { get; set; }
    /// <summary>QuantityToPay × UnitCost.</summary>
    public decimal UnpaidAmount { get; set; }
}

public sealed class BukinistkaSupplyListResponse
{
    public List<BukinistkaSupplyListItem> Items { get; set; } = [];
}

/// <summary>
/// Create a local FromKirma supply (Kirma→Buk return) for accounting only.
/// Does not modify Odoo or Shopify inventory.
/// </summary>
public sealed class BukinistkaSupplyCreateRequest
{
    public DateOnly Date { get; set; }
    public List<BukinistkaSupplyCreateLine> Products { get; set; } = [];
}

public sealed class BukinistkaSupplyCreateLine
{
    public int OdooProductId { get; set; }
    public string ProductName { get; set; } = string.Empty;
    public string? ProductAuthor { get; set; }
    public int Quantity { get; set; }
    public decimal UnitCost { get; set; }
}

public sealed class BukinistkaSupplyCreateResponse
{
    public int SupplyId { get; set; }
}

public sealed class BukinistkaSupplyUpdateDateRequest
{
    public DateOnly Date { get; set; }
}

public sealed class BukinistkaSupplyUpdateQuantityRequest
{
    /// <summary>Absolute quantity (&gt; 0). Sign is preserved from the existing line.</summary>
    public int Quantity { get; set; }
}
