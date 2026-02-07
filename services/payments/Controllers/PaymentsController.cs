using Microsoft.AspNetCore.Mvc;
using PayMesh.Payments.Services;
using Microsoft.AspNetCore.Http;
using PayMesh.Shared.Contracts;

namespace PayMesh.Payments.Controllers;

/// <summary>
/// Payment Authorization API
/// </summary>
[ApiController]
[Route("api/v1/payments")]
[Produces("application/json")]
public class PaymentsController : ControllerBase
{
    private readonly PaymentService _service;

    public PaymentsController(PaymentService service)
    {
        _service = service;
    }

    /// <summary>
    /// Authorize a new payment.
    /// Requires header: X-Idempotency-Key (UUID)
    /// </summary>
    /// <param name="request">Payment authorization payload</param>
    /// <returns>Authorization result</returns>
    /// <response code="200">Authorization processed (success or decline)</response>
    /// <response code="400">Validation error</response>
    /// <response code="401">Missing or invalid service token</response>
    /// <response code="500">Internal error</response>
    [HttpPost("authorize")]
    [ProducesResponseType(typeof(ApiResponse<PaymentAuthorizationResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> Authorize([FromBody] PaymentAuthorizationRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.IdempotencyKey))
        {
            return BadRequest(new ApiResponse<object>
            {
                Success    = false,
                Error      = "X-Idempotency-Key header is required.",
                StatusCode = 400,
                TraceId    = HttpContext.Request.Headers.GetCommaSeparatedValues("X-Request-Id").FirstOrDefault()
            });
        }

        // Stamp the source so downstream consumers know who originated this
        request.Source = "payments-service";

        var result = await _service.AuthorizeAsync(request);

        return Ok(new ApiResponse<PaymentAuthorizationResponse>
        {
            Success    = result.Status == PaymentStatus.Authorized,
            Data      = result,
            StatusCode = 200,
            TraceId   = request.CorrelationId.ToString()
        });
    }

    /// <summary>
    /// Retrieve a payment by ID.
    /// </summary>
    /// <param name="paymentId">Payment UUID</param>
    /// <returns>Payment details</returns>
    /// <response code="200">Payment found</response>
    /// <response code="404">Payment not found</response>
    [HttpGet("{paymentId:guid}")]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetPayment(Guid paymentId)
    {
        var payment = await _service.GetPaymentAsync(paymentId);
        if (payment is null)
            return NotFound(new ApiResponse<object>
            {
                Success    = false,
                Error     = $"Payment {paymentId} not found.",
                StatusCode = 404
            });

        return Ok(new ApiResponse<object>
        {
            Success    = true,
            Data      = payment,
            StatusCode = 200
        });
    }

    /// <summary>
    /// List payments for a merchant (paginated).
    /// </summary>
    /// <param name="merchantId">Merchant identifier</param>
    /// <param name="page">Page number (default 1)</param>
    /// <param name="pageSize">Items per page (default 20, max 100)</param>
    /// <returns>Paginated payment list</returns>
    [HttpGet]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status200OK)]
    public async Task<IActionResult> ListPayments(
        [FromQuery] string merchantId,
        [FromQuery] int page     = 1,
        [FromQuery] int pageSize = 20)
    {
        pageSize = Math.Clamp(pageSize, 1, 100);
        page     = Math.Max(1, page);

        var (items, total) = await _service.ListPaymentsAsync(merchantId, page, pageSize);

        return Ok(new ApiResponse<object>
        {
            Success    = true,
            Data      = new
            {
                Items      = items,
                Pagination = new { Page = page, PageSize = pageSize, Total = total, TotalPages = (int)Math.Ceiling((double)total / pageSize) }
            },
            StatusCode = 200
        });
    }
}
