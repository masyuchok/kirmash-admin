namespace backend.Models
{
    public class SupplyProduct
    {
        public int Id { get; set; }

        public int SupplyId { get; set; }
        public Supply Supply { get; set; } = default!;

        public string ShopifyProductId { get; set; } = string.Empty;
        /// <summary>Empty when the line applies to the product default (legacy) or single implicit variant.</summary>
        public string ShopifyVariantId { get; set; } = string.Empty;
        /// <summary>
        /// Optional display title (e.g. Bukinistka ledger lines from Odoo catalog).
        /// Empty for legacy Kirma admin supplies that resolve titles elsewhere.
        /// </summary>
        public string ProductTitle { get; set; } = string.Empty;
        public string ProductAuthor { get; set; } = string.Empty;
        public int Quantity { get; set; }
        public decimal SupplierPrice { get; set; }
        public decimal VatRatePercent { get; set; } = 23m;
        public decimal MarginPercent { get; set; }
        public decimal SalePrice { get; set; }
        public bool SyncWithShopify { get; set; } = true;
        /// <summary>
        /// Historical return already processed: kept in supply ledger, no re-validation or Shopify deduction.
        /// </summary>
        public bool IsReturnFinalized { get; set; }
    }
}
