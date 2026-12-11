namespace backend.Models;

public class ProductVatRate
{
    public int Id { get; set; }
    public string ShopifyProductId { get; set; } = string.Empty;
    public decimal VatRatePercent { get; set; } = 23m;
    public DateTime UpdatedAtUtc { get; set; }
}
