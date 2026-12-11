using Microsoft.AspNetCore.Http;

namespace backend.Models
{
    public class VatReportInvoiceUploadRequest
    {
        public IFormFile? File { get; set; }
        /// <summary>Optional supplier hint for invoice product matching.</summary>
        public int? SupplierId { get; set; }
        /// <summary>
        /// When true, match invoice lines against the full supply catalog
        /// without requiring a supplier (used for manual report rows).
        /// </summary>
        public bool MatchFullCatalog { get; set; }
    }
}
