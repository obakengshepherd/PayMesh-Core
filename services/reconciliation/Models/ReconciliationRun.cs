using PayMesh.Shared.Contracts;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace PayMesh.Reconciliation.Models;

/// <summary>
/// A reconciliation run — represents one execution of the matching engine
/// for a specific merchant and time window.
/// </summary>
[Table("reconciliation_runs")]
public class ReconciliationRun
{
    public Guid                  Id               { get; set; } = Guid.NewGuid();
    public string                IdempotencyKey   { get; set; } = string.Empty;
    public string                MerchantId       { get; set; } = string.Empty;

    // ── Time window being reconciled
    public DateTimeOffset        PeriodStart      { get; set; }
    public DateTimeOffset        PeriodEnd        { get; set; }

    // ── Results summary
    public ReconciliationStatus  Status           { get; set; } = ReconciliationStatus.Pending;
    public int                   TotalRecords     { get; set; }
    public int                   MatchedRecords   { get; set; }
    public int                   DiscrepancyCount { get; set; }
    public decimal               DiscrepancyAmount { get; set; }

    // ── Audit
    public DateTimeOffset        CreatedAt        { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset        UpdatedAt        { get; set; } = DateTimeOffset.UtcNow;
    public Guid?                 CorrelationId    { get; set; }

    [ConcurrencyCheck]
    public long                  Version          { get; set; } = 0;
}

/// <summary>
/// One discrepancy found during a reconciliation run.
/// </summary>
[Table("reconciliation_discrepancies")]
public class ReconciliationDiscrepancy
{
    public Guid   Id                  { get; set; } = Guid.NewGuid();
    public Guid   ReconciliationRunId { get; set; }   // FK → ReconciliationRun.Id
    public Guid   PaymentId           { get; set; }

    public decimal ExpectedAmount     { get; set; }
    public decimal ActualAmount       { get; set; }
    public string  ExpectedStatus     { get; set; } = string.Empty;
    public string  ActualStatus       { get; set; } = string.Empty;

    /// <summary>
    /// MISSING | AMOUNT_MISMATCH | STATUS_MISMATCH | DUPLICATE
    /// </summary>
    public string  DiscrepancyType    { get; set; } = string.Empty;
    public bool    Resolved           { get; set; } = false;
    public string? ResolutionNote     { get; set; }

    public DateTimeOffset CreatedAt   { get; set; } = DateTimeOffset.UtcNow;
}
