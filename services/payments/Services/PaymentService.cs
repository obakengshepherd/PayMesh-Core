using PayMesh.Payments.Data;
using PayMesh.Payments.Models;
using PayMesh.Shared.Contracts;
using PayMesh.Shared.Messaging;
using Microsoft.EntityFrameworkCore;
using Serilog;

namespace PayMesh.Payments.Services;

/// <summary>
/// Payment authorization orchestrator.
///
/// Responsibilities:
///   1. Idempotency check at the DB layer (belt-and-suspenders with the middleware).
///   2. Validate business rules (amount > 0, supported currency, etc.).
///   3. Persist the payment in PENDING state.
///   4. Simulate the upstream bank authorization call (in prod: HttpClient to acquirer).
///   5. Update status to AUTHORIZED or FAILED.
///   6. Publish the outcome event so Settlement / Reconciliation can react.
/// </summary>
public class PaymentService
{
    private readonly PaymentsDbContext _db;
    private readonly EventPublisher   _publisher;
    private readonly Serilog.ILogger  _logger;

    // ── In production these would be injected config values
    private static readonly TimeSpan AuthorizationWindow = TimeSpan.FromHours(24);

    public PaymentService(PaymentsDbContext db, EventPublisher publisher)
    {
        _db        = db;
        _publisher = publisher;
        _logger    = Log.Logger;
    }

    /// <summary>
    /// Core entry-point.  Returns the response DTO that the controller serializes.
    /// </summary>
    public async Task<PaymentAuthorizationResponse> AuthorizeAsync(PaymentAuthorizationRequest request)
    {
        _logger.Information(
            "Authorizing payment | merchant={Merchant} | amount={Amount} {Ccy} | idempotencyKey={Key}",
            request.MerchantId, request.Amount, request.Currency, request.IdempotencyKey);

        // ── 1. DB-layer idempotency guard
        var existing = await _db.Payments
            .FirstOrDefaultAsync(p => p.IdempotencyKey == request.IdempotencyKey);

        if (existing != null)
        {
            _logger.Information("Idempotent replay (DB hit) for key {Key}", request.IdempotencyKey);
            return BuildResponse(existing);
        }

        // ── 2. Business validation
        if (request.Amount <= 0)
            return ErrorResponse(request.PaymentId, "INVALID_AMOUNT", "Amount must be greater than zero.");

        if (string.IsNullOrWhiteSpace(request.MerchantId))
            return ErrorResponse(request.PaymentId, "MISSING_MERCHANT", "MerchantId is required.");

        // ── 3. Create payment record (PENDING)
        var payment = new Payment
        {
            Id              = request.PaymentId,
            IdempotencyKey  = request.IdempotencyKey,
            MerchantId      = request.MerchantId,
            CustomerId      = request.CustomerId,
            Amount          = request.Amount,
            Currency        = request.Currency,
            Method          = request.Method,
            Description     = request.Description,
            Status          = PaymentStatus.Pending,
            CorrelationId   = request.CorrelationId,
            Metadata        = request.Metadata
        };

        _db.Payments.Add(payment);
        await _db.SaveChangesAsync();;

        _logger.Information("Payment {Id} persisted in PENDING state", payment.Id);

        // ── 4. Simulate acquirer authorization
        //    In production: replace with HttpClient call to the payment acquirer.
        //    Wrapped in try/catch so a network failure doesn't crash the service.
        try
        {
            var (success, authCode) = await SimulateAcquirerAuthorizationAsync(payment);

            if (success)
            {
                payment.Status            = PaymentStatus.Authorized;
                payment.AuthorizationCode = authCode;
                payment.AuthorizedAt      = DateTimeOffset.UtcNow;
                payment.AuthExpiry        = DateTimeOffset.UtcNow.Add(AuthorizationWindow);
            }
            else
            {
                payment.Status       = PaymentStatus.Failed;
                payment.ErrorCode    = "ACQUIRER_DECLINED";
                payment.ErrorMessage = "Authorization declined by acquiring bank.";
            }
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Acquirer call failed for payment {Id}", payment.Id);
            payment.Status       = PaymentStatus.Failed;
            payment.ErrorCode    = "ACQUIRER_UNREACHABLE";
            payment.ErrorMessage = "Could not reach acquiring bank. Retry later.";
        }

        payment.UpdatedAt = DateTimeOffset.UtcNow;
        payment.Version++;
        await _db.SaveChangesAsync();

        // ── 5. Publish event
        var eventType = payment.Status == PaymentStatus.Authorized
            ? PayMeshEvents.PaymentAuthorized
            : PayMeshEvents.PaymentFailed;

        _publisher.Publish(BuildResponse(payment), eventType);
        _logger.Information("Payment {Id} → {Status}", payment.Id, payment.Status);

        return BuildResponse(payment);
    }

    /// <summary>
    /// Retrieve a payment by ID — used by the GET endpoint.
    /// </summary>
    public async Task<Payment?> GetPaymentAsync(Guid paymentId) =>
        await _db.Payments.FirstOrDefaultAsync(p => p.Id == paymentId);

    /// <summary>
    /// List payments for a merchant with pagination.
    /// </summary>
    public async Task<(List<Payment> Items, int Total)> ListPaymentsAsync(
        string merchantId, int page, int pageSize)
    {
        var query = _db.Payments.Where(p => p.MerchantId == merchantId);
        var total = await query.CountAsync();
        var items = await query
            .OrderByDescending(p => p.CreatedAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync();

        return (items, total);
    }

    // ─────────────────────────────────────────────
    // SIMULATED ACQUIRER — replace with real HTTP call in production
    // ─────────────────────────────────────────────
    private static async Task<(bool Success, string? AuthCode)> SimulateAcquirerAuthorizationAsync(Payment payment)
    {
        // Simulate network latency (50–200 ms)
        await Task.Delay(Random.Shared.Next(50, 200));

        // Simulate a 90% success rate
        if (Random.Shared.NextDouble() <= 0.90)
            return (true, $"AUTH-{Guid.NewGuid().ToString("N")[..12].ToUpper()}");

        return (false, null);
    }

    // ─────────────────────────────────────────────
    private static PaymentAuthorizationResponse BuildResponse(Payment p) => new()
    {
        PaymentId         = p.Id,
        Status            = p.Status,
        AuthorizationCode = p.AuthorizationCode,
        ErrorCode         = p.ErrorCode,
        ErrorMessage      = p.ErrorMessage,
        ExpiresAt         = p.AuthExpiry
    };

    private static PaymentAuthorizationResponse ErrorResponse(Guid paymentId, string code, string msg) => new()
    {
        PaymentId    = paymentId,
        Status       = PaymentStatus.Failed,
        ErrorCode    = code,
        ErrorMessage = msg
    };
}
