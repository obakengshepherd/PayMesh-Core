using PayMesh.Shared.Contracts;

namespace PayMesh.Settlements.Models;

/// <summary>
/// A settlement batch — groups N authorized payments into one bank submission.
///
/// In SA banking:
///   - BankReference is the NAPS / BankservAfrica reference returned after submission.
///   - Settlements are typically processed in daily batches (end-of-day sweep).
/// </summary>
[Microsoft.EntityFrameworkCore.Table("settlements")]
public class Settlement
{
    public Guid             Id               { get; set; } = Guid.NewGuid();
    public string           IdempotencyKey   { get; set; } = string.Empty;
    public string           MerchantId       { get; set; } = string.Empty;

    // ── Batch composition (stored as JSON array of payment IDs)
    public List<Guid>       PaymentIds       { get; set; } = new();

    // ── Financials
    public decimal          TotalAmount      { get; set; }
    public Currency         Currency         { get; set; }
    public decimal          FeeAmount        { get; set; }       // platform fee
    public decimal          NetAmount        { get; set; }       // TotalAmount - FeeAmount

    // ── State
    public SettlementStatus Status           { get; set; } = SettlementStatus.Pending;
    public string?          BankReference    { get; set; }
    public string?          ErrorCode        { get; set; }
    public string?          ErrorMessage     { get; set; }

    // ── Audit
    public DateTimeOffset   CreatedAt        { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset   UpdatedAt        { get; set; } = DateTimeOffset.UtcNow;
    public Guid?            CorrelationId    { get; set; }

    [Microsoft.EntityFrameworkCore.ConcurrencyToken]
    public long             Version          { get; set; } = 0;
}
