using backend.Models;
using backend.Services;
using Microsoft.AspNetCore.Mvc;

namespace backend.Controllers;

[ApiController]
[Route( "bukinistka/supplies" )]
public class BukinistkaSuppliesController : ControllerBase
{
    private readonly BukinistkaSupplyService _supplies;

    public BukinistkaSuppliesController( BukinistkaSupplyService supplies )
    {
        _supplies = supplies;
    }

    /// <summary>
    /// Bukinistka portal: Kirma supply documents for the Bukinistka supplier.
    /// </summary>
    [HttpGet]
    public async Task<ActionResult<BukinistkaSupplyListResponse>> List(
        CancellationToken cancellationToken )
    {
        try
        {
            return Ok( await _supplies.ListAsync( Request, cancellationToken ) );
        }
        catch (UnauthorizedAccessException ex)
        {
            return Unauthorized( new { error = ex.Message } );
        }
        catch (Exception ex)
        {
            return BadRequest( new { error = ex.Message } );
        }
    }

    /// <summary>
    /// Create a FromKirma supply for local accounting only (no Odoo / Shopify edits).
    /// </summary>
    [HttpPost]
    public async Task<ActionResult<BukinistkaSupplyCreateResponse>> Create(
        [FromBody] BukinistkaSupplyCreateRequest request,
        CancellationToken cancellationToken )
    {
        try
        {
            return Ok( await _supplies.CreateFromKirmaAsync(
                Request,
                request ?? new BukinistkaSupplyCreateRequest(),
                cancellationToken ) );
        }
        catch (UnauthorizedAccessException ex)
        {
            return Unauthorized( new { error = ex.Message } );
        }
        catch (Exception ex)
        {
            return BadRequest( new { error = ex.Message } );
        }
    }

    /// <summary>Update supply document date (local accounting only).</summary>
    [HttpPatch( "{supplyId:int}" )]
    public async Task<ActionResult> UpdateDate(
        int supplyId,
        [FromBody] BukinistkaSupplyUpdateDateRequest request,
        CancellationToken cancellationToken )
    {
        try
        {
            await _supplies.UpdateDateAsync(
                Request,
                supplyId,
                request ?? new BukinistkaSupplyUpdateDateRequest(),
                cancellationToken );
            return Ok( new { ok = true } );
        }
        catch (UnauthorizedAccessException ex)
        {
            return Unauthorized( new { error = ex.Message } );
        }
        catch (Exception ex)
        {
            return BadRequest( new { error = ex.Message } );
        }
    }

    /// <summary>Update quantity on one supply line. Local DB only.</summary>
    [HttpPatch( "lines/{supplyLineId:int}" )]
    public async Task<ActionResult> UpdateLineQuantity(
        int supplyLineId,
        [FromBody] BukinistkaSupplyUpdateQuantityRequest request,
        CancellationToken cancellationToken )
    {
        try
        {
            await _supplies.UpdateLineQuantityAsync(
                Request,
                supplyLineId,
                request ?? new BukinistkaSupplyUpdateQuantityRequest(),
                cancellationToken );
            return Ok( new { ok = true } );
        }
        catch (UnauthorizedAccessException ex)
        {
            return Unauthorized( new { error = ex.Message } );
        }
        catch (Exception ex)
        {
            return BadRequest( new { error = ex.Message } );
        }
    }

    /// <summary>Delete one supply line (and empty supply header). Local DB only.</summary>
    [HttpDelete( "lines/{supplyLineId:int}" )]
    public async Task<ActionResult> DeleteLine(
        int supplyLineId,
        CancellationToken cancellationToken )
    {
        try
        {
            await _supplies.DeleteLineAsync( Request, supplyLineId, cancellationToken );
            return Ok( new { ok = true } );
        }
        catch (UnauthorizedAccessException ex)
        {
            return Unauthorized( new { error = ex.Message } );
        }
        catch (Exception ex)
        {
            return BadRequest( new { error = ex.Message } );
        }
    }
}
