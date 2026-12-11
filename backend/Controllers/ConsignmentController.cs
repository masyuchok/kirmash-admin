using backend.Models;
using backend.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace backend.Controllers;

[ApiController]
[Route( "consignment" )]
[Authorize]
public sealed class ConsignmentController : ControllerBase
{
    private readonly ConsignmentSellerService _sellers;
    private readonly ConsignmentTransferService _transfers;
    private readonly ConsignmentInvoiceService _invoices;

    public ConsignmentController(
        ConsignmentSellerService sellers,
        ConsignmentTransferService transfers,
        ConsignmentInvoiceService invoices )
    {
        _sellers = sellers;
        _transfers = transfers;
        _invoices = invoices;
    }

    [HttpGet( "sellers" )]
    public async Task<ActionResult<List<ConsignmentSellerDto>>> ListSellers(
        CancellationToken cancellationToken )
    {
        try
        {
            return Ok( await _sellers.ListAsync( cancellationToken ) );
        }
        catch (Exception ex)
        {
            return StatusCode( 500, new { error = "Памылка спісу прадаўцоў", details = ex.Message } );
        }
    }

    [HttpGet( "sellers/{id:int}" )]
    public async Task<ActionResult<ConsignmentSellerDto>> GetSeller(
        int id,
        CancellationToken cancellationToken )
    {
        try
        {
            return Ok( await _sellers.GetAsync( id, cancellationToken ) );
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest( new { error = ex.Message } );
        }
        catch (Exception ex)
        {
            return StatusCode( 500, new { error = "Памылка прадаўца", details = ex.Message } );
        }
    }

    [HttpPost( "sellers" )]
    public async Task<ActionResult<ConsignmentSellerDto>> CreateSeller(
        [FromBody] ConsignmentSellerUpsertRequest? request,
        CancellationToken cancellationToken )
    {
        if (request is null)
        {
            return BadRequest( new { error = "Пусты запыт стварэння прадаўца." } );
        }

        try
        {
            return Ok( await _sellers.CreateAsync( request, cancellationToken ) );
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest( new { error = ex.Message } );
        }
        catch (Exception ex)
        {
            return StatusCode( 500, new { error = "Памылка стварэння прадаўца", details = ex.Message } );
        }
    }

    [HttpPut( "sellers/{id:int}" )]
    public async Task<ActionResult<ConsignmentSellerDto>> UpdateSeller(
        int id,
        [FromBody] ConsignmentSellerUpsertRequest? request,
        CancellationToken cancellationToken )
    {
        if (request is null)
        {
            return BadRequest( new { error = "Пусты запыт абнаўлення прадаўца." } );
        }

        try
        {
            return Ok( await _sellers.UpdateAsync( id, request, cancellationToken ) );
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest( new { error = ex.Message } );
        }
        catch (Exception ex)
        {
            return StatusCode( 500, new { error = "Памылка абнаўлення прадаўца", details = ex.Message } );
        }
    }

    [HttpGet( "transfers" )]
    public async Task<ActionResult<List<ConsignmentTransferListItemDto>>> ListTransfers(
        CancellationToken cancellationToken )
    {
        try
        {
            return Ok( await _transfers.ListAsync( cancellationToken ) );
        }
        catch (Exception ex)
        {
            return StatusCode( 500, new { error = "Памылка спісу перадач", details = ex.Message } );
        }
    }

    [HttpGet( "transfers/{id:int}" )]
    public async Task<ActionResult<ConsignmentTransferDetailsDto>> GetTransfer(
        int id,
        CancellationToken cancellationToken )
    {
        try
        {
            return Ok( await _transfers.GetAsync( id, cancellationToken ) );
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest( new { error = ex.Message } );
        }
        catch (Exception ex)
        {
            return StatusCode( 500, new { error = "Памылка перадачы", details = ex.Message } );
        }
    }

    [HttpPost( "transfers" )]
    public async Task<ActionResult<ConsignmentTransferDetailsDto>> CreateTransfer(
        [FromBody] ConsignmentTransferCreateRequest request,
        CancellationToken cancellationToken )
    {
        try
        {
            return Ok( await _transfers.CreateAsync( request, cancellationToken ) );
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest( new { error = ex.Message } );
        }
        catch (Exception ex)
        {
            return StatusCode( 500, new { error = "Памылка стварэння перадачы", details = ex.Message } );
        }
    }

    [HttpPost( "transfers/{id:int}/invoice" )]
    public async Task<ActionResult<ConsignmentInvoiceResultDto>> CreateInvoice(
        int id,
        [FromBody] ConsignmentInvoiceCreateRequest request,
        CancellationToken cancellationToken )
    {
        try
        {
            return Ok( await _invoices.CreateInvoiceAsync( id, request, cancellationToken ) );
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest( new { error = ex.Message } );
        }
        catch (Exception ex)
        {
            return StatusCode( 500, new { error = "Памылка фактуры", details = ex.Message } );
        }
    }
}
