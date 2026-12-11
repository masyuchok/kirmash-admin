namespace backend.Models;

public class VatReportManualRowItemsReplaceRequest
{
    public string? OrderNumber { get; set; }
    public List<VatReportForeignRowItemCreateRequest> Items { get; set; } = [];
}
