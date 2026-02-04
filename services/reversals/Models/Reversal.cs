using PayMesh.Shared.Contracts;

namespace PayMesh.Reversals.Models;

/// <summary>
/// Reversal record.
///
/// Key design decisions:
///   - OriginalPaymentId links back to the Payments service.
///     Cross-service FK is intentionally NOT enforced at the DB level
///     (each service owns its own schema — event-sourcing style).
///     The business logic layer validates existence via the Payments API.
///   - AmountRequested vs AmountReversed — partial reversals may settle
///     for less than requested (e.g., bank caps).
///   - ExpiresAt: SA regulations mandate reversal windows (typically 30 days).
/// </summary>
[Microsoft.EntityFrameworkCore.Table("reversals")]
public class Reversal
{
    public Guid            Id                  { get; set; } = Guid.NewGuid();
    public string          IdempotencyKey      { get; set; } = string.Empty;
    public Guid            OriginalPaymentId   { get; set; }
    public string          Reason              { get; set; } = string.Empty;
    public string          InitiatedBy         { get; set; } = string.Empty;   // operator ID / "system"

    // ── Financials
    public decimal         AmountRequested     { get; set; }
    public decimal         AmountReversed      { get; set; }   // final settled amount (may differ)
    public Currency        Currency            { get; set; }

    // ── State
    public ReversalStatus  Status              { get; set; } = ReversalStatus.Pending;
    public string?         BankReference       { get; set; }
    public string?         ErrorCode           { get; set; }
    public string?         ErrorMessage        { get; set; }

    // ── Compliance
    public DateTimeOffset  ExpiresAt           { get; set; }   // reversal window deadline

    // ── Audit
    public DateTimeOffset  CreatedAt           { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset  UpdatedAt           { get; set; } = DateTimeOffset.UtcNow;
    public Guid?           CorrelationId       { get; set; }

    [Microsoft.EntityFrameworkCore.ConcurrencyToken]
    public long            Version             { get; set; } = 0;
}
