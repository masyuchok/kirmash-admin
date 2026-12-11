namespace backend.Models;

public class ConsignmentSeller
{
    public int Id { get; set; }
    public string CompanyName { get; set; } = string.Empty;
    public string Nip { get; set; } = string.Empty;
    public string CountryCode { get; set; } = string.Empty;
    public string Address { get; set; } = string.Empty;
    public string City { get; set; } = string.Empty;
    public string PostalCode { get; set; } = string.Empty;
    public string? Email { get; set; }
    public string? Phone { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }

    public List<ConsignmentTransfer> Transfers { get; set; } = new();
    public List<ConsignmentInvoice> Invoices { get; set; } = new();
}

public class ConsignmentTransfer
{
    public int Id { get; set; }
    public int SellerId { get; set; }
    public ConsignmentSeller Seller { get; set; } = null!;
    public DateTime TransferredAtUtc { get; set; }
    public bool DecreaseStock { get; set; }
    public string? Note { get; set; }
    public DateTime CreatedAtUtc { get; set; }

    public List<ConsignmentTransferLine> Lines { get; set; } = new();
}

public class ConsignmentTransferLine
{
    public int Id { get; set; }
    public int TransferId { get; set; }
    public ConsignmentTransfer Transfer { get; set; } = null!;
    public string ShopifyProductId { get; set; } = string.Empty;
    public string ShopifyVariantId { get; set; } = string.Empty;
    public string ProductName { get; set; } = string.Empty;
    public int Quantity { get; set; }
    public decimal UnitPrice { get; set; }
    public int RemainingQuantity { get; set; }
    public int? OdooProductId { get; set; }

    public List<ConsignmentInvoiceLine> InvoiceLines { get; set; } = new();
}

public class ConsignmentInvoice
{
    public int Id { get; set; }
    public int SellerId { get; set; }
    public ConsignmentSeller Seller { get; set; } = null!;
    public string InvoiceNumber { get; set; } = string.Empty;
    public DateTime InvoiceDateUtc { get; set; }
    public int VatReportId { get; set; }
    public int? VatReportRowId { get; set; }
    public string? ShopifyOrderId { get; set; }
    public DateTime CreatedAtUtc { get; set; }

    public List<ConsignmentInvoiceLine> Lines { get; set; } = new();
}

public class ConsignmentInvoiceLine
{
    public int Id { get; set; }
    public int InvoiceId { get; set; }
    public ConsignmentInvoice Invoice { get; set; } = null!;
    public int TransferLineId { get; set; }
    public ConsignmentTransferLine TransferLine { get; set; } = null!;
    public int Quantity { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal VatRatePercent { get; set; }
}

public class ConsignmentSellerDto
{
    public int Id { get; set; }
    public string CompanyName { get; set; } = string.Empty;
    public string Nip { get; set; } = string.Empty;
    public string CountryCode { get; set; } = string.Empty;
    public string Address { get; set; } = string.Empty;
    public string City { get; set; } = string.Empty;
    public string PostalCode { get; set; } = string.Empty;
    public string? Email { get; set; }
    public string? Phone { get; set; }
}

public class ConsignmentSellerUpsertRequest
{
    // All strings nullable so ASP.NET NRT does not inject [Required] before our Apply().
    public string? CompanyName { get; set; }
    public string? Nip { get; set; }
    public string? CountryCode { get; set; }
    public string? Address { get; set; }
    public string? City { get; set; }
    public string? PostalCode { get; set; }
    public string? Email { get; set; }
    public string? Phone { get; set; }
}

public class ConsignmentTransferLineCreateRequest
{
    public string ShopifyProductId { get; set; } = string.Empty;
    public string? ShopifyVariantId { get; set; }
    public string ProductName { get; set; } = string.Empty;
    public int Quantity { get; set; }
    public decimal UnitPrice { get; set; }
}

public class ConsignmentTransferCreateRequest
{
    public int SellerId { get; set; }
    public DateTime TransferredAtUtc { get; set; }
    public bool DecreaseStock { get; set; }
    public string? Note { get; set; }
    public List<ConsignmentTransferLineCreateRequest> Lines { get; set; } = [];
}

public class ConsignmentTransferLineDto
{
    public int Id { get; set; }
    public string ShopifyProductId { get; set; } = string.Empty;
    public string ShopifyVariantId { get; set; } = string.Empty;
    public string ProductName { get; set; } = string.Empty;
    public int Quantity { get; set; }
    public decimal UnitPrice { get; set; }
    public int RemainingQuantity { get; set; }
    public int? OdooProductId { get; set; }
}

public class ConsignmentTransferListItemDto
{
    public int Id { get; set; }
    public int SellerId { get; set; }
    public string SellerName { get; set; } = string.Empty;
    public string SellerCountryCode { get; set; } = string.Empty;
    public DateTime TransferredAtUtc { get; set; }
    public bool DecreaseStock { get; set; }
    public string? Note { get; set; }
    public int TotalQuantity { get; set; }
    public int RemainingQuantity { get; set; }
    public int LineCount { get; set; }
}

public class ConsignmentTransferDetailsDto
{
    public int Id { get; set; }
    public int SellerId { get; set; }
    public ConsignmentSellerDto Seller { get; set; } = new();
    public DateTime TransferredAtUtc { get; set; }
    public bool DecreaseStock { get; set; }
    public string? Note { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public List<ConsignmentTransferLineDto> Lines { get; set; } = [];
    public List<ConsignmentInvoiceSummaryDto> Invoices { get; set; } = [];
}

public class ConsignmentInvoiceSummaryDto
{
    public int Id { get; set; }
    public string InvoiceNumber { get; set; } = string.Empty;
    public DateTime InvoiceDateUtc { get; set; }
    public int VatReportId { get; set; }
    public int? VatReportRowId { get; set; }
    public int TotalQuantity { get; set; }
    public decimal GrossAmount { get; set; }
}

public class ConsignmentInvoiceLineRequest
{
    public int TransferLineId { get; set; }
    public int Quantity { get; set; }
    public decimal UnitPrice { get; set; }
}

public class ConsignmentInvoiceCreateRequest
{
    public string InvoiceNumber { get; set; } = string.Empty;
    public DateTime InvoiceDateUtc { get; set; }
    public decimal? VatRatePercent { get; set; }
    public List<ConsignmentInvoiceLineRequest> Lines { get; set; } = [];
}

public class ConsignmentInvoiceResultDto
{
    public int InvoiceId { get; set; }
    public int VatReportId { get; set; }
    public int? VatReportRowId { get; set; }
    public int PeriodYear { get; set; }
    public int PeriodMonth { get; set; }
    public string InvoiceNumber { get; set; } = string.Empty;
    public string ReportType { get; set; } = string.Empty;
    public decimal GrossAmount { get; set; }
}

public class ProductHistoryConsignmentEvent
{
    public string DateUtc { get; set; } = string.Empty;
    public int TransferId { get; set; }
    public string SellerName { get; set; } = string.Empty;
    public string ShopifyVariantId { get; set; } = string.Empty;
    public string VariantTitle { get; set; } = string.Empty;
    public int Quantity { get; set; }
    public bool DecreaseStock { get; set; }
}
