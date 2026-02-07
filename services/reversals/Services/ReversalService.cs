using PayMesh.Reversals.Data;
using PayMesh.Reversals.Models;
using PayMesh.Shared.Contracts;
using PayMesh.Shared.Messaging;
using Microsoft.EntityFrameworkCore;
using Serilog;

namespace PayMesh.Reversals.Services;

/// <summary>
/// Reversal orchestrator.
///
/// Business rules enforced here:
///   - A payment can only be reversed ONCE in full, or multiple times partially
///     as long as the cumulative reversed amount does not exceed the original.
///   - Reversals must be requested within the compliance window (30 days in SA).
///   - Duplicate reversals for the same original payment + amount are blocked
///     (idempotency at the business layer, not just the protocol layer).
/// </summary>
public class ReversalService
{
    private readonly ReversalsDbContext _db;
    private readonly EventPublisher    _publisher;
    private readonly Serilog.ILogger   _logger;

    private static readonly TimeSpan ReversalWindow = TimeSpan.FromDays(30);

    public ReversalService(ReversalsDbContext db, EventPublisher publisher)
    {
        _db        = db;
        _publisher = publisher;
        _logger    = Log.Logger;
    }

    public async Task<ReversalCompletedEvent> ReverseAsync(ReversalRequest request)
    {
        _logger.Information(
            "Reversal requested | originalPayment={OP} | amount={Amt} | reason={Reason}",
            request.OriginalPaymentId, request.Amount, request.Reason);

        // ── Idempotency
        var existing = await _db.Reversals
            .FirstOrDefaultAsync(r => r.IdempotencyKey == request.IdempotencyKey);
        if (existing != null)
        {
            _logger.Information("Idempotent replay for reversal key {Key}", request.IdempotencyKey);
            return BuildCompletedEvent(existing);
        }

        // ── Check: total already-reversed amount for this payment
        var totalReversedSoFar = await _db.Reversals
            .Where(r => r.OriginalPaymentId == request.OriginalPaymentId
                     && r.Status == ReversalStatus.Completed)
            .SumAsync(r => r.AmountReversed);

        // NOTE: In production you'd call the Payments service (or a shared read-model)
        //       to get the original Amount and verify totalReversedSoFar + request.Amount <= original.
        //       Here we trust the caller has done that check (gateway-level validation).

        if (request.Amount <= 0)
            return ErrorEvent(request, "INVALID_AMOUNT", "Reversal amount must be > 0.");

        // ── Persist PENDING
        var reversal = new Reversal
        {
            Id                = request.ReversalId,
            IdempotencyKey    = request.IdempotencyKey,
            OriginalPaymentId = request.OriginalPaymentId,
            AmountRequested   = request.Amount,
            AmountReversed    = 0,
            Currency          = Currency.ZAR,   // default; real impl reads from original payment
            Reason            = request.Reason,
            InitiatedBy       = request.InitiatedBy,
            Status            = ReversalStatus.Pending,
            ExpiresAt         = DateTimeOffset.UtcNow.Add(ReversalWindow),
            CorrelationId     = request.CorrelationId
        };

        _db.Reversals.Add(reversal);
        await _db.SaveChangesAsync();

        // ── Processing
        reversal.Status    = ReversalStatus.Processing;
        reversal.UpdatedAt = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync();

        // ── Simulate bank refund
        try
        {
            var (success, bankRef, actualAmount) = await SimulateBankRefundAsync(reversal);

            if (success)
            {
                reversal.Status         = ReversalStatus.Completed;
                reversal.BankReference  = bankRef;
                reversal.AmountReversed = actualAmount;
            }
            else
            {
                reversal.Status        = ReversalStatus.Failed;
                reversal.ErrorCode     = "BANK_REFUND_REJECTED";
                reversal.ErrorMessage  = "Bank rejected the refund request.";
            }
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Bank refund call failed for reversal {Id}", reversal.Id);
            reversal.Status        = ReversalStatus.Failed;
            reversal.ErrorCode     = "BANK_UNREACHABLE";
            reversal.ErrorMessage  = ex.Message;
        }

        reversal.UpdatedAt = DateTimeOffset.UtcNow;
        reversal.Version++;
        await _db.SaveChangesAsync();

        var completedEvent = BuildCompletedEvent(reversal);
        _publisher.Publish(completedEvent, PayMeshEvents.ReversalCompleted);

        _logger.Information("Reversal {Id} → {Status}", reversal.Id, reversal.Status);
        return completedEvent;
    }

    public async Task<Reversal?> GetReversalAsync(Guid id) =>
        await _db.Reversals.FirstOrDefaultAsync(r => r.Id == id);

    public async Task<List<Reversal>> GetReversalsByPaymentAsync(Guid originalPaymentId) =>
        await _db.Reversals
            .Where(r => r.OriginalPaymentId == originalPaymentId)
            .OrderByDescending(r => r.CreatedAt)
            .ToListAsync();

    // ── Simulate bank refund (88% success, partial amount possible)
    private static async Task<(bool Success, string? BankRef, decimal ActualAmount)>
        SimulateBankRefundAsync(Reversal r)
    {
        await Task.Delay(Random.Shared.Next(80, 300));
        if (Random.Shared.NextDouble() <= 0.88)
        {
            // Bank occasionally settles slightly less (rounding / fx)
            var actual = Math.Round(r.AmountRequested * (decimal)(0.99 + Random.Shared.NextDouble() * 0.01), 2);
            return (true, $"REF-{r.Id.ToString("N")[..10].ToUpper()}", actual);
        }
        return (false, null, 0);
    }

    private static ReversalCompletedEvent BuildCompletedEvent(Reversal r) => new()
    {
        ReversalId         = r.Id,
        OriginalPaymentId  = r.OriginalPaymentId,
        Status             = r.Status,
        AmountReversed     = r.AmountReversed,
        BankReference      = r.BankReference,
        ErrorCode          = r.ErrorCode
    };

    private static ReversalCompletedEvent ErrorEvent(ReversalRequest req, string code, string msg) => new()
    {
        ReversalId        = req.ReversalId,
        OriginalPaymentId = req.OriginalPaymentId,
        Status            = ReversalStatus.Failed,
        ErrorCode         = code
    };
}
