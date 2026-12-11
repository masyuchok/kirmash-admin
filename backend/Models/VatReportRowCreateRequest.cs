namespace backend.Models
{
    public class VatReportRowCreateRequest
    {
        public string OrderNumber { get; set; } = string.Empty;
        public DateTime OrderDateUtc { get; set; }
        public decimal VatRatePercent { get; set; }
        public decimal GrossAmount { get; set; }
        public decimal VatAmount { get; set; }
        public decimal NetAmount { get; set; }
        public string? ShopifyOrderId { get; set; }
        /// <summary>Optional note for manual Poland rows (required when Items is empty).</summary>
        public string? Comment { get; set; }
        /// <summary>Optional product lines for custom (non-Shopify) Poland orders.</summary>
        public List<VatReportForeignRowItemCreateRequest>? Items { get; set; }
    }
}
