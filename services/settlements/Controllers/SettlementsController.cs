using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using PayMesh.Settlements.Services;
using PayMesh.Shared.Contracts;

namespace PayMesh.Settlements.Controllers;

/// <summary>
/// Settlement API
/// </summary>
[ApiController]
[Route("api/v1/settlements")]
[Produces("application/json")]
public class SettlementsController : ControllerBase
{
    private readonly SettlementService _service;

    public SettlementsController(SettlementService service)
    {
        _service = service;
    }

    /// <summary>
    /// Submit a settlement batch.
    /// Requires header: X-Idempotency-Key (UUID)
    /// </summary>
    /// <param name="request">Settlement batch payload</param>
    /// <returns>Settlement result</returns>
    [HttpPost]
    [ProducesResponseType(typeof(ApiResponse<SettlementCompletedEvent>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> Settle([FromBody] SettlementRequest request)
    {
        if (request.PaymentIds.Count == 0)
            return BadRequest(new ApiResponse<object>
            {
                Success    = false,
                Error     = "At least one PaymentId is required.",
                StatusCode = 400
            });

        if (request.TotalAmount <= 0)
            return BadRequest(new ApiResponse<object>
            {
                Success    = false,
                Error     = "TotalAmount must be greater than zero.",
                StatusCode = 400
            });

        request.Source = "settlements-service";
        var result = await _service.SettleAsync(request);

        return Ok(new ApiResponse<SettlementCompletedEvent>
        {
            Success    = result.Status == SettlementStatus.Completed,
            Data      = result,
            StatusCode = 200,
            TraceId   = request.CorrelationId.ToString()
        });
    }

    /// <summary>
    /// Get a settlement by ID.
    /// </summary>
    [HttpGet("{settlementId:guid}")]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetSettlement(Guid settlementId)
    {
        var settlement = await _service.GetSettlementAsync(settlementId);
        if (settlement is null)
            return NotFound(new ApiResponse<object> { Success = false, Error = "Not found.", StatusCode = 404 });

        return Ok(new ApiResponse<object> { Success = true, Data = settlement, StatusCode = 200 });
    }

    /// <summary>
    /// List settlements for a merchant (paginated).
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> ListSettlements(
        [FromQuery] string merchantId,
        [FromQuery] int page     = 1,
        [FromQuery] int pageSize = 20)
    {
        pageSize = Math.Clamp(pageSize, 1, 100);
        var (items, total) = await _service.ListSettlementsAsync(merchantId, Math.Max(1, page), pageSize);

        return Ok(new ApiResponse<object>
        {
            Success = true,
            Data    = new { Items = items, Pagination = new { Page = page, PageSize = pageSize, Total = total } },
            StatusCode = 200
        });
    }
}


