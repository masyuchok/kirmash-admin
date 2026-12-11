using backend.Models;
using backend.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace backend.Controllers
{
    [ApiController]
    [Route( "[controller]" )]
    [Authorize]
    public class ReportsController : Controller
    {
        private readonly VatReportService _service;
        private readonly InvoiceExpenseExtractionService _invoiceExtraction;

        public ReportsController(
            VatReportService service,
            InvoiceExpenseExtractionService invoiceExtraction )
        {
            _service = service;
            _invoiceExtraction = invoiceExtraction;
        }

        [HttpGet]
        public async Task<ActionResult<List<VatReportListItem>>> GetAll()
        {
            try
            {
                List<VatReportListItem> reports = await _service.GetAllAsync();
                return Ok( reports );
            }
            catch (Exception ex)
            {
                return StatusCode( 500, new { error = "Памылка атрымання справаздач", details = ex.Message } );
            }
        }

        [HttpGet( "periods" )]
        public async Task<ActionResult<List<VatReportPeriodListItem>>> GetPeriodSummaries()
        {
            try
            {
                List<VatReportPeriodListItem> periods = await _service.GetPeriodSummariesAsync();
                return Ok( periods );
            }
            catch (Exception ex)
            {
                return StatusCode( 500, new { error = "Памылка атрымання справаздач", details = ex.Message } );
            }
        }

        [HttpPost( "generate" )]
        public async Task<ActionResult<VatReportListItem>> Generate( [FromBody] VatReportGenerateRequest request )
        {
            try
            {
                VatReportListItem created = await _service.GenerateAsync(
                    request.PeriodYear,
                    request.PeriodMonth,
                    request.Type
                );
                return Ok( created );
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest( new { error = ex.Message } );
            }
            catch (Exception ex)
            {
                return StatusCode( 500, new { error = "Памылка генерацыі справаздачы", details = ex.Message } );
            }
        }

        [HttpGet( "unpaid/link-options" )]
        public async Task<ActionResult<VatReportUnpaidLinkOptionsResponse>> GetUnpaidLinkOptions(
            [FromQuery] int supplierId,
            [FromQuery] int periodYear,
            [FromQuery] int periodMonth,
            [FromQuery] string shopifyProductId )
        {
            try
            {
                VatReportUnpaidLinkOptionsResponse options = await _service.GetUnpaidLinkOptionsAsync(
                    supplierId,
                    periodYear,
                    periodMonth,
                    shopifyProductId );
                return Ok( options );
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest( new { error = ex.Message } );
            }
            catch (Exception ex)
            {
                return StatusCode( 500, new { error = "Памылка атрымання варыянтаў прывязкі", details = ex.Message } );
            }
        }

        [HttpPost( "unpaid/link" )]
        public async Task<IActionResult> LinkUnpaidProduct( [FromBody] VatReportUnpaidLinkRequest request )
        {
            try
            {
                await _service.LinkUnpaidProductAsync( request );
                return Ok();
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest( new { error = ex.Message } );
            }
            catch (Exception ex)
            {
                return StatusCode( 500, new { error = "Памылка прывязкі неаплочанага тавару", details = ex.Message } );
            }
        }

        [HttpGet( "allocation-debug" )]
        public async Task<ActionResult<VatReportProductAllocationDebugResponse>> GetAllocationDebug(
            [FromQuery] string title )
        {
            try
            {
                if (string.IsNullOrWhiteSpace( title ))
                {
                    return BadRequest( new { error = "Параметр title абавязковы." } );
                }

                VatReportProductAllocationDebugResponse debug =
                    await _service.GetProductAllocationDebugAsync( title );
                return Ok( debug );
            }
            catch (Exception ex)
            {
                return StatusCode( 500, new { error = "Памылка дыягностыкі размеркавання", details = ex.Message } );
            }
        }

        [HttpGet( "{id:int}/combined-details" )]
        public async Task<ActionResult<VatReportCombinedDetailsResponse>> GetCombinedDetails( int id )
        {
            try
            {
                VatReportCombinedDetailsResponse details = await _service.GetCombinedDetailsAsync( id );
                return Ok( details );
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest( new { error = ex.Message } );
            }
            catch (Exception ex)
            {
                return StatusCode( 500, new { error = "Памылка атрымання злучанай справаздачы", details = ex.Message } );
            }
        }

        [HttpGet( "{id:int}" )]
        public async Task<ActionResult<VatReportDetailsResponse>> GetDetails( int id )
        {
            try
            {
                VatReportDetailsResponse details = await _service.GetDetailsAsync( id );
                return Ok( details );
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest( new { error = ex.Message } );
            }
            catch (Exception ex)
            {
                return StatusCode( 500, new { error = "Памылка атрымання дэталяў справаздачы", details = ex.Message } );
            }
        }

        [HttpGet( "{id:int}/source-orders" )]
        public async Task<ActionResult<List<VatReportSourceOrderOption>>> GetSourceOrders(
            int id,
            [FromQuery] int? year = null,
            [FromQuery] int? month = null )
        {
            try
            {
                List<VatReportSourceOrderOption> options = await _service.GetSourceOrderOptionsAsync(
                    id,
                    year,
                    month );
                return Ok( options );
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest( new { error = ex.Message } );
            }
            catch (Exception ex)
            {
                return StatusCode( 500, new { error = "Памылка атрымання спісу замоў", details = ex.Message } );
            }
        }

        [HttpPost( "{id:int}/lock" )]
        public async Task<ActionResult<List<VatReportListItem>>> Lock( int id )
        {
            try
            {
                List<VatReportListItem> updated = await _service.SetLockedAsync( id, locked: true );
                return Ok( updated );
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest( new { error = ex.Message } );
            }
            catch (Exception ex)
            {
                return StatusCode( 500, new { error = "Памылка блакавання справаздачы", details = ex.Message } );
            }
        }

        [HttpPost( "{id:int}/unlock" )]
        public async Task<ActionResult<List<VatReportListItem>>> Unlock( int id )
        {
            try
            {
                List<VatReportListItem> updated = await _service.SetLockedAsync( id, locked: false );
                return Ok( updated );
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest( new { error = ex.Message } );
            }
            catch (Exception ex)
            {
                return StatusCode( 500, new { error = "Памылка разблакавання справаздачы", details = ex.Message } );
            }
        }

        [HttpPost( "{id:int}/regenerate" )]
        public async Task<ActionResult<VatReportListItem>> Regenerate( int id )
        {
            try
            {
                VatReportListItem updated = await _service.RegenerateAsync( id );
                return Ok( updated );
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest( new { error = ex.Message } );
            }
            catch (Exception ex)
            {
                return StatusCode( 500, new { error = "Памылка перегенерацыі справаздачы", details = ex.Message } );
            }
        }

        [HttpPatch( "rows/{rowId:int}" )]
        public async Task<IActionResult> UpdateRow( int rowId, [FromBody] VatReportRowUpdateRequest request )
        {
            try
            {
                await _service.UpdateRowAsync(
                    rowId,
                    request.VatRatePercent,
                    request.GrossAmount,
                    request.VatAmount,
                    request.NetAmount,
                    request.ShippingGrossAmount,
                    request.OrderNumber
                );
                return Ok();
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest( new { error = ex.Message } );
            }
            catch (Exception ex)
            {
                return StatusCode( 500, new { error = "Памылка захавання радка справаздачы", details = ex.Message } );
            }
        }

        [HttpPatch( "rows/items/{itemId:int}" )]
        public async Task<IActionResult> UpdateRowItemVat( int itemId, [FromBody] VatReportRowItemUpdateRequest request )
        {
            try
            {
                await _service.UpdateRowItemVatAsync( itemId, request.VatRatePercent );
                return Ok();
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest( new { error = ex.Message } );
            }
            catch (Exception ex)
            {
                return StatusCode( 500, new { error = "Памылка захавання VAT па тавары", details = ex.Message } );
            }
        }

        [HttpPut( "rows/{rowId:int}/items" )]
        public async Task<IActionResult> ReplaceManualRowItems(
            int rowId,
            [FromBody] VatReportManualRowItemsReplaceRequest request )
        {
            try
            {
                await _service.ReplaceManualRowItemsAsync( rowId, request );
                return Ok();
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest( new { error = ex.Message } );
            }
            catch (Exception ex)
            {
                return StatusCode( 500, new
                {
                    error = "Памылка рэдагавання кніг у заказе",
                    details = FormatExceptionDetails( ex )
                } );
            }
        }

        [HttpPost( "{id:int}/rows" )]
        public async Task<IActionResult> AddRow( int id, [FromBody] VatReportRowCreateRequest request )
        {
            try
            {
                await _service.AddRowAsync( id, request );
                return Ok();
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest( new { error = ex.Message } );
            }
            catch (Exception ex)
            {
                return StatusCode( 500, new { error = "Памылка дадання радка справаздачы", details = ex.Message } );
            }
        }

        [HttpDelete( "rows/{rowId:int}" )]
        public async Task<IActionResult> DeleteRow( int rowId )
        {
            try
            {
                await _service.DeleteRowAsync( rowId );
                return Ok();
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest( new { error = ex.Message } );
            }
            catch (Exception ex)
            {
                return StatusCode( 500, new { error = "Памылка выдалення радка справаздачы", details = ex.Message } );
            }
        }

        [HttpPost( "{id:int}/expenses" )]
        public async Task<IActionResult> AddExpense( int id, [FromBody] VatReportExpenseCreateRequest request )
        {
            try
            {
                int expenseId = await _service.AddExpenseAsync( id, request );
                return Ok( new { id = expenseId } );
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest( new { error = ex.Message } );
            }
            catch (Exception ex)
            {
                return StatusCode( 500, new { error = "Памылка дадання расходу", details = ex.Message } );
            }
        }

        [HttpPost( "expenses/extract-invoice" )]
        [RequestSizeLimit( 10 * 1024 * 1024 )]
        public async Task<ActionResult<VatReportExpenseInvoiceExtractResult>> ExtractExpenseInvoice(
            [FromForm] VatReportInvoiceUploadRequest request,
            CancellationToken cancellationToken )
        {
            try
            {
                IFormFile? file = request.File;
                if (file is null || file.Length == 0)
                {
                    return BadRequest( new { error = "Файл не абраны." } );
                }

                string contentType = string.IsNullOrWhiteSpace( file.ContentType )
                    ? "application/octet-stream"
                    : file.ContentType;
                await using MemoryStream ms = new();
                await file.CopyToAsync( ms, cancellationToken );
                VatReportExpenseInvoiceExtractResult result =
                    await _invoiceExtraction.ExtractAsync(
                        ms.ToArray(),
                        file.FileName,
                        contentType,
                        request.SupplierId,
                        request.MatchFullCatalog,
                        cancellationToken );
                return Ok( result );
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest( new { error = ex.Message } );
            }
            catch (Exception ex)
            {
                return StatusCode( 500, new { error = "Памылка распазнавання фактуры", details = ex.Message } );
            }
        }

        [HttpPost( "{id:int}/cash-sales" )]
        public async Task<IActionResult> AddCashSale( int id, [FromBody] VatReportCashSaleCreateRequest request )
        {
            try
            {
                int cashSaleId = await _service.AddCashSaleAsync( id, request );
                return Ok( new { id = cashSaleId } );
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest( new { error = ex.Message } );
            }
            catch (Exception ex)
            {
                return StatusCode( 500, new { error = "Памылка дадання наяўнай продажы", details = ex.Message } );
            }
        }

        [HttpDelete( "cash-sales/{cashSaleId:int}" )]
        public async Task<IActionResult> DeleteCashSale( int cashSaleId )
        {
            try
            {
                await _service.DeleteCashSaleAsync( cashSaleId );
                return Ok();
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest( new { error = ex.Message } );
            }
            catch (Exception ex)
            {
                return StatusCode( 500, new { error = "Памылка выдалення наяўнай продажы", details = ex.Message } );
            }
        }

        [HttpPut( "expenses/{expenseId:int}" )]
        public async Task<IActionResult> UpdateExpense( int expenseId, [FromBody] VatReportExpenseCreateRequest request )
        {
            try
            {
                await _service.UpdateExpenseAsync( expenseId, request );
                return Ok();
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest( new { error = ex.Message } );
            }
            catch (Exception ex)
            {
                return StatusCode( 500, new { error = "Памылка змянення расходу", details = ex.Message } );
            }
        }

        [HttpPatch( "expenses/{expenseId:int}/paid" )]
        public async Task<IActionResult> UpdateExpensePaid(
            int expenseId,
            [FromBody] VatReportExpensePaidUpdateRequest request )
        {
            try
            {
                await _service.UpdateExpensePaidAsync( expenseId, request.IsPaid );
                return Ok();
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest( new { error = ex.Message } );
            }
            catch (Exception ex)
            {
                return StatusCode( 500, new { error = "Памылка змянення аплаты", details = ex.Message } );
            }
        }

        [HttpDelete( "expenses/{expenseId:int}" )]
        public async Task<IActionResult> DeleteExpense( int expenseId )
        {
            try
            {
                await _service.DeleteExpenseAsync( expenseId );
                return Ok();
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest( new { error = ex.Message } );
            }
            catch (Exception ex)
            {
                return StatusCode( 500, new { error = "Памылка выдалення расходу", details = ex.Message } );
            }
        }

        [HttpPost( "{id:int}/foreign-rows" )]
        public async Task<IActionResult> AddForeignRow( int id, [FromBody] VatReportForeignRowCreateRequest request )
        {
            try
            {
                string shopifyOrderId = await _service.AddForeignRowAsync( id, request );
                return Ok( new { shopifyOrderId } );
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest( new { error = ex.Message } );
            }
            catch (Exception ex)
            {
                return StatusCode( 500, new { error = "Памылка дадання замежнага радка", details = ex.Message } );
            }
        }

        [HttpPost( "rows/{rowId:int}/move-to-foreign" )]
        public async Task<IActionResult> MoveRowToForeign( int rowId, [FromBody] MoveVatReportRowToForeignRequest request )
        {
            try
            {
                await _service.MoveRowToForeignAsync( rowId, request.DeliveryName, request.DeliveryAddress );
                return Ok();
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest( new { error = ex.Message } );
            }
            catch (Exception ex)
            {
                return StatusCode( 500, new { error = "Памылка пераносу радка ў замежныя", details = ex.Message } );
            }
        }

        [HttpPost( "rows/{rowId:int}/invoice" )]
        [RequestSizeLimit( 10 * 1024 * 1024 )]
        public async Task<IActionResult> UploadInvoice( int rowId, [FromForm] VatReportInvoiceUploadRequest request )
        {
            try
            {
                IFormFile? file = request.File;
                if (file is null || file.Length == 0)
                {
                    return BadRequest( new { error = "Файл не абраны." } );
                }
                string contentType = string.IsNullOrWhiteSpace( file.ContentType ) ? "application/octet-stream" : file.ContentType;
                await using MemoryStream ms = new();
                await file.CopyToAsync( ms );
                await _service.UploadRowInvoiceAsync( rowId, file.FileName, contentType, ms.ToArray() );
                return Ok();
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest( new { error = ex.Message } );
            }
            catch (Exception ex)
            {
                return StatusCode( 500, new { error = "Памылка загрузкі фактуры", details = ex.Message } );
            }
        }

        [HttpPost( "expenses/{expenseId:int}/invoice" )]
        [RequestSizeLimit( 10 * 1024 * 1024 )]
        public async Task<IActionResult> UploadExpenseInvoice( int expenseId, [FromForm] VatReportInvoiceUploadRequest request )
        {
            try
            {
                IFormFile? file = request.File;
                if (file is null || file.Length == 0)
                {
                    return BadRequest( new { error = "Файл не абраны." } );
                }
                string contentType = string.IsNullOrWhiteSpace( file.ContentType ) ? "application/octet-stream" : file.ContentType;
                await using MemoryStream ms = new();
                await file.CopyToAsync( ms );
                await _service.UploadExpenseInvoiceAsync( expenseId, file.FileName, contentType, ms.ToArray() );
                return Ok();
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest( new { error = ex.Message } );
            }
            catch (Exception ex)
            {
                return StatusCode( 500, new { error = "Памылка загрузкі фактуры", details = ex.Message } );
            }
        }

        [HttpGet( "expenses/{expenseId:int}/invoice" )]
        public async Task<IActionResult> DownloadExpenseInvoice( int expenseId )
        {
            try
            {
                (string fileName, string contentType, byte[] data) = await _service.GetExpenseInvoiceAsync( expenseId );
                return File( data, contentType, fileName );
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest( new { error = ex.Message } );
            }
            catch (Exception ex)
            {
                return StatusCode( 500, new { error = "Памылка загрузкі фактуры", details = ex.Message } );
            }
        }

        [HttpGet( "rows/{rowId:int}/invoice" )]
        public async Task<IActionResult> DownloadInvoice( int rowId )
        {
            try
            {
                (string fileName, string contentType, byte[] data) = await _service.GetRowInvoiceAsync( rowId );
                return File( data, contentType, fileName );
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest( new { error = ex.Message } );
            }
            catch (Exception ex)
            {
                return StatusCode( 500, new { error = "Памылка загрузкі фактуры", details = ex.Message } );
            }
        }

        private static string FormatExceptionDetails( Exception ex )
        {
            List<string> parts = new();
            for (Exception? current = ex; current is not null; current = current.InnerException)
            {
                string message = (current.Message ?? string.Empty).Trim();
                if (message.Length == 0)
                {
                    continue;
                }

                if (parts.Count == 0 || !string.Equals( parts[^1], message, StringComparison.Ordinal ))
                {
                    parts.Add( message );
                }
            }

            return parts.Count > 0 ? string.Join( " → ", parts ) : "Невядомая памылка.";
        }
    }
}
