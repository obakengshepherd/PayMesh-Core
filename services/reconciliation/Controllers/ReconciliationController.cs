using Microsoft.AspNetCore.Mvc;
using PayMesh.Reconciliation.Services;
using PayMesh.Shared.Contracts;

namespace PayMesh.Reconciliation.Controllers;

/// <summary>
/// Reconciliation API
/// </summary>
[ApiController]
[Route("api/v1/reconciliation")]
[Produces("application/json")]
public class ReconciliationController : ControllerBase
{
    private readonly ReconciliationService _service;

    public ReconciliationController(ReconciliationService service)
    {
        _service = service;
    }

    /// <summary>
    /// Trigger a reconciliation run for a merchant and time window.
    /// Requires header: X-Idempotency-Key (UUID)
    /// </summary>
    /// <param name="request">Reconciliation parameters</param>
    /// <returns>Full reconciliation result with discrepancies</returns>
    [HttpPost("run")]
    [ProducesResponseType(typeof(ApiResponse<ReconciliationResult>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> RunReconciliation([FromBody] ReconciliationRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.MerchantId))
            return BadRequest(new ApiResponse<object>
            {
                Success = false, Error = "MerchantId is required.", StatusCode = 400
            });

        if (request.PeriodStart >= request.PeriodEnd)
            return BadRequest(new ApiResponse<object>
            {
                Success = false, Error = "PeriodStart must be before PeriodEnd.", StatusCode = 400
            });

        request.Source = "reconciliation-service";
        var result = await _service.RunReconciliationAsync(request);

        return Ok(new ApiResponse<ReconciliationResult>
        {
            Success    = result.Status != ReconciliationStatus.Failed,
            Data      = result,
            StatusCode = 200,
            TraceId   = request.CorrelationId.ToString()
        });
    }

    /// <summary>
    /// Get a reconciliation run by ID.
    /// </summary>
    [HttpGet("runs/{runId:guid}")]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetRun(Guid runId)
    {
        var run = await _service.GetRunAsync(runId);
        if (run is null)
            return NotFound(new ApiResponse<object> { Success = false, Error = "Run not found.", StatusCode = 404 });

        return Ok(new ApiResponse<object> { Success = true, Data = run, StatusCode = 200 });
    }

    /// <summary>
    /// List all discrepancies for a reconciliation run.
    /// </summary>
    [HttpGet("runs/{runId:guid}/discrepancies")]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetDiscrepancies(Guid runId)
    {
        var discrepancies = await _service.GetDiscrepanciesAsync(runId);
        return Ok(new ApiResponse<object> { Success = true, Data = discrepancies, StatusCode = 200 });
    }

    /// <summary>
    /// Mark a discrepancy as resolved with an operator note.
    /// </summary>
    /// <param name="discrepancyId">Discrepancy UUID</param>
    /// <param name="body">Resolution payload</param>
    [HttpPatch("discrepancies/{discrepancyId:guid}/resolve")]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> ResolveDiscrepancy(
        Guid discrepancyId,
        [FromBody] { string Note; } body)
    {
        var resolved = await _service.ResolveDiscrepancyAsync(discrepancyId, body.Note);
        if (!resolved)
            return NotFound(new ApiResponse<object> { Success = false, Error = "Discrepancy not found.", StatusCode = 404 });

        return Ok(new ApiResponse<object>
        {
            Success    = true,
            Data      = new { Message = $"Discrepancy {discrepancyId} resolved." },
            StatusCode = 200
        });
    }
}
