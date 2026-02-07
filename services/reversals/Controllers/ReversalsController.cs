using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using PayMesh.Reversals.Services;
using PayMesh.Shared.Contracts;

namespace PayMesh.Reversals.Controllers;

/// <summary>
/// Reversal API
/// </summary>
[ApiController]
[Route("api/v1/reversals")]
[Produces("application/json")]
public class ReversalsController : ControllerBase
{
    private readonly ReversalService _service;

    public ReversalsController(ReversalService service)
    {
        _service = service;
    }

    /// <summary>
    /// Request a payment reversal (full or partial).
    /// Requires header: X-Idempotency-Key (UUID)
    /// </summary>
    /// <param name="request">Reversal payload</param>
    /// <returns>Reversal outcome</returns>
    [HttpPost]
    [ProducesResponseType(typeof(ApiResponse<ReversalCompletedEvent>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> Reverse([FromBody] ReversalRequest request)
    {
        if (request.OriginalPaymentId == Guid.Empty)
            return BadRequest(new ApiResponse<object>
            {
                Success = false, Error = "OriginalPaymentId is required.", StatusCode = 400
            });

        if (request.Amount <= 0)
            return BadRequest(new ApiResponse<object>
            {
                Success = false, Error = "Amount must be greater than zero.", StatusCode = 400
            });

        if (string.IsNullOrWhiteSpace(request.Reason))
            return BadRequest(new ApiResponse<object>
            {
                Success = false, Error = "Reason is required for audit compliance.", StatusCode = 400
            });

        request.Source = "reversals-service";
        var result = await _service.ReverseAsync(request);

        return Ok(new ApiResponse<ReversalCompletedEvent>
        {
            Success    = result.Status == ReversalStatus.Completed,
            Data      = result,
            StatusCode = 200,
            TraceId   = request.CorrelationId.ToString()
        });
    }

    /// <summary>
    /// Get a reversal by ID.
    /// </summary>
    [HttpGet("{reversalId:guid}")]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetReversal(Guid reversalId)
    {
        var reversal = await _service.GetReversalAsync(reversalId);
        if (reversal is null)
            return NotFound(new ApiResponse<object> { Success = false, Error = "Not found.", StatusCode = 404 });

        return Ok(new ApiResponse<object> { Success = true, Data = reversal, StatusCode = 200 });
    }

    /// <summary>
    /// Get all reversals for a given original payment.
    /// </summary>
    [HttpGet("by-payment/{originalPaymentId:guid}")]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetByPayment(Guid originalPaymentId)
    {
        var reversals = await _service.GetReversalsByPaymentAsync(originalPaymentId);
        return Ok(new ApiResponse<object> { Success = true, Data = reversals, StatusCode = 200 });
    }
}


