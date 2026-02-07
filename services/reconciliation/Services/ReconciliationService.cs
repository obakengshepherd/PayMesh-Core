using PayMesh.Reconciliation.Data;
using PayMesh.Reconciliation.Models;
using PayMesh.Shared.Contracts;
using PayMesh.Shared.Messaging;
using Microsoft.EntityFrameworkCore;
using Serilog;

namespace PayMesh.Reconciliation.Services;

/// <summary>
/// Reconciliation engine.
///
/// Algorithm (simplified two-way match):
///   1. Pull "internal" records   — what PayMesh believes happened.
///   2. Pull "external" records   — what the bank says actually happened.
///      (In production: parse bank statement file (MT940 / CSV) or call bank API.)
///   3. Match on PaymentId.
///   4. For each mismatch: classify as MISSING | AMOUNT_MISMATCH | STATUS_MISMATCH | DUPLICATE.
///   5. Persist discrepancies → publish result event.
///
/// Why this matters for enterprise:
///   - Regulators (SARB, FSCA) require daily reconciliation.
///   - SLA breaches in recon = fines.
///   - This service is the "trust but verify" layer.
/// </summary>
public class ReconciliationService
{
    private readonly ReconciliationDbContext _db;
    private readonly EventPublisher         _publisher;
    private readonly Serilog.ILogger        _logger;

    public ReconciliationService(ReconciliationDbContext db, EventPublisher publisher)
    {
        _db        = db;
        _publisher = publisher;
        _logger    = Log.Logger;
    }

    public async Task<ReconciliationResult> RunReconciliationAsync(ReconciliationRequest request)
    {
        _logger.Information(
            "Reconciliation started | merchant={M} | period={Start}→{End}",
            request.MerchantId, request.PeriodStart, request.PeriodEnd);

        // ── Idempotency
        var existing = await _db.ReconciliationRuns
            .FirstOrDefaultAsync(r => r.IdempotencyKey == request.IdempotencyKey);
        if (existing != null)
        {
            _logger.Information("Idempotent replay for reconciliation {Key}", request.IdempotencyKey);
            return await BuildResultAsync(existing);
        }

        // ── Create run record
        var run = new ReconciliationRun
        {
            Id              = request.ReconciliationId,
            IdempotencyKey  = request.IdempotencyKey,
            MerchantId      = request.MerchantId,
            PeriodStart     = request.PeriodStart,
            PeriodEnd       = request.PeriodEnd,
            Status          = ReconciliationStatus.Running,
            CorrelationId   = request.CorrelationId
        };

        _db.ReconciliationRuns.Add(run);
        await _db.SaveChangesAsync();

        try
        {
            // ── 1. Pull internal ledger (simulated)
            var internalRecords = GenerateInternalRecords(request.MerchantId, request.PeriodStart, request.PeriodEnd);

            // ── 2. Pull external bank statement (simulated)
            var externalRecords = GenerateExternalRecords(internalRecords);

            // ── 3. Run the matching engine
            var discrepancies = MatchRecords(internalRecords, externalRecords);

            // ── 4. Persist discrepancies
            foreach (var disc in discrepancies)
            {
                disc.ReconciliationRunId = run.Id;
                _db.ReconciliationDiscrepancies.Add(disc);
            }

            // ── 5. Update run summary
            run.TotalRecords      = internalRecords.Count;
            run.MatchedRecords    = internalRecords.Count - discrepancies.Count;
            run.DiscrepancyCount  = discrepancies.Count;
            run.DiscrepancyAmount = discrepancies.Sum(d => Math.Abs(d.ExpectedAmount - d.ActualAmount));
            run.Status            = discrepancies.Count > 0
                ? ReconciliationStatus.HasDiscrepancies
                : ReconciliationStatus.Completed;
            run.UpdatedAt         = DateTimeOffset.UtcNow;
            run.Version++;

            await _db.SaveChangesAsync();

            _logger.Information(
                "Reconciliation {Id} complete | matched={M}/{T} | discrepancies={D}",
                run.Id, run.MatchedRecords, run.TotalRecords, run.DiscrepancyCount);
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Reconciliation run {Id} failed", run.Id);
            run.Status    = ReconciliationStatus.Failed;
            run.UpdatedAt = DateTimeOffset.UtcNow;
            await _db.SaveChangesAsync();
        }

        var result = await BuildResultAsync(run);
        _publisher.Publish(result, PayMeshEvents.ReconciliationTriggered);
        return result;
    }

    public async Task<ReconciliationRun?> GetRunAsync(Guid id) =>
        await _db.ReconciliationRuns.FirstOrDefaultAsync(r => r.Id == id);

    public async Task<List<ReconciliationDiscrepancy>> GetDiscrepanciesAsync(Guid runId) =>
        await _db.ReconciliationDiscrepancies
            .Where(d => d.ReconciliationRunId == runId)
            .OrderByDescending(d => d.CreatedAt)
            .ToListAsync();

    /// <summary>
    /// Mark a discrepancy as resolved with an operator note.
    /// </summary>
    public async Task<bool> ResolveDiscrepancyAsync(Guid discrepancyId, string note)
    {
        var disc = await _db.ReconciliationDiscrepancies.FindAsync(discrepancyId);
        if (disc is null) return false;

        disc.Resolved       = true;
        disc.ResolutionNote = note;
        await _db.SaveChangesAsync();
        return true;
    }

    // ─────────────────────────────────────────────────────────────
    // MATCHING ENGINE
    // ─────────────────────────────────────────────────────────────
    private static List<ReconciliationDiscrepancy> MatchRecords(
        List<InternalRecord>  internal_,
        List<ExternalRecord>  external_)
    {
        var discrepancies = new List<ReconciliationDiscrepancy>();
        var externalMap   = external_.ToDictionary(e => e.PaymentId);
        var matchedExtIds = new HashSet<Guid>();

        foreach (var rec in internal_)
        {
            if (!externalMap.TryGetValue(rec.PaymentId, out var ext))
            {
                // Payment exists internally but NOT in bank statement → MISSING
                discrepancies.Add(new ReconciliationDiscrepancy
                {
                    PaymentId        = rec.PaymentId,
                    ExpectedAmount   = rec.Amount,
                    ActualAmount     = 0,
                    ExpectedStatus   = rec.Status,
                    ActualStatus     = "MISSING",
                    DiscrepancyType  = "MISSING"
                });
                continue;
            }

            matchedExtIds.Add(ext.PaymentId);

            // Amount mismatch
            if (Math.Abs(rec.Amount - ext.Amount) > 0.01m)
            {
                discrepancies.Add(new ReconciliationDiscrepancy
                {
                    PaymentId       = rec.PaymentId,
                    ExpectedAmount  = rec.Amount,
                    ActualAmount    = ext.Amount,
                    ExpectedStatus  = rec.Status,
                    ActualStatus    = ext.Status,
                    DiscrepancyType = "AMOUNT_MISMATCH"
                });
            }
            // Status mismatch
            else if (rec.Status != ext.Status)
            {
                discrepancies.Add(new ReconciliationDiscrepancy
                {
                    PaymentId       = rec.PaymentId,
                    ExpectedAmount  = rec.Amount,
                    ActualAmount    = ext.Amount,
                    ExpectedStatus  = rec.Status,
                    ActualStatus    = ext.Status,
                    DiscrepancyType = "STATUS_MISMATCH"
                });
            }
        }

        // Payments in bank statement but NOT internally → DUPLICATE / ghost
        foreach (var ext in external_)
        {
            if (!matchedExtIds.Contains(ext.PaymentId))
            {
                discrepancies.Add(new ReconciliationDiscrepancy
                {
                    PaymentId       = ext.PaymentId,
                    ExpectedAmount  = 0,
                    ActualAmount    = ext.Amount,
                    ExpectedStatus  = "UNKNOWN",
                    ActualStatus    = ext.Status,
                    DiscrepancyType = "DUPLICATE"
                });
            }
        }

        return discrepancies;
    }

    // ─────────────────────────────────────────────────────────────
    // SIMULATED DATA SOURCES
    // In production:
    //   - Internal: query Payments DB / event store
    //   - External: parse bank MT940 file or call bank reconciliation API
    // ─────────────────────────────────────────────────────────────
    private static List<InternalRecord> GenerateInternalRecords(
        string merchantId, DateTimeOffset start, DateTimeOffset end)
    {
        var rng     = new Random(merchantId.GetHashCode());
        var count   = rng.Next(10, 50);
        var records = new List<InternalRecord>();

        for (int i = 0; i < count; i++)
        {
            records.Add(new InternalRecord
            {
                PaymentId = Guid.NewGuid(),
                Amount    = Math.Round((decimal)(rng.NextDouble() * 9000 + 100), 2),
                Status    = rng.NextDouble() > 0.1 ? "SETTLED" : "AUTHORIZED",
                Timestamp = start.AddSeconds(rng.Next(0, (int)(end - start).TotalSeconds))
            });
        }
        return records;
    }

    private static List<ExternalRecord> GenerateExternalRecords(List<InternalRecord> internal_)
    {
        var rng      = Random.Shared;
        var external = new List<ExternalRecord>();

        foreach (var rec in internal_)
        {
            var r = rng.NextDouble();

            if (r < 0.80)
            {
                // Perfect match (80%)
                external.Add(new ExternalRecord { PaymentId = rec.PaymentId, Amount = rec.Amount, Status = rec.Status });
            }
            else if (r < 0.88)
            {
                // Amount mismatch (8%) — bank rounded differently
                external.Add(new ExternalRecord
                {
                    PaymentId = rec.PaymentId,
                    Amount    = rec.Amount + (decimal)(rng.NextDouble() * 2 - 1),   // ±1 ZAR
                    Status    = rec.Status
                });
            }
            else if (r < 0.94)
            {
                // Status mismatch (6%) — bank shows PENDING, we show SETTLED
                external.Add(new ExternalRecord { PaymentId = rec.PaymentId, Amount = rec.Amount, Status = "PENDING" });
            }
            // else: MISSING from bank statement (6%) — don't add to external
        }

        // Add 2-3 ghost payments (appear in bank, not in our records)
        for (int i = 0; i < rng.Next(1, 4); i++)
        {
            external.Add(new ExternalRecord
            {
                PaymentId = Guid.NewGuid(),
                Amount    = Math.Round((decimal)(rng.NextDouble() * 500 + 10), 2),
                Status    = "SETTLED"
            });
        }

        return external;
    }

    // ── Tiny internal DTOs for the matching logic
    private class InternalRecord { public Guid PaymentId { get; set; } public decimal Amount { get; set; } public string Status { get; set; } public DateTimeOffset Timestamp { get; set; } }
    private class ExternalRecord { public Guid PaymentId { get; set; } public decimal Amount { get; set; } public string Status { get; set; } }

    private async Task<ReconciliationResult> BuildResultAsync(ReconciliationRun run)
    {
        var discrepancies = await _db.ReconciliationDiscrepancies
            .Where(d => d.ReconciliationRunId == run.Id)
            .ToListAsync();

        return new ReconciliationResult
        {
            ReconciliationId  = run.Id,
            Status            = run.Status,
            TotalRecords      = run.TotalRecords,
            MatchedRecords    = run.MatchedRecords,
            DiscrepancyCount  = run.DiscrepancyCount,
            DiscrepancyAmount = run.DiscrepancyAmount,
            Discrepancies     = discrepancies.Select(d => new DiscrepancyDetail
            {
                PaymentId      = d.PaymentId,
                ExpectedAmount = d.ExpectedAmount,
                ActualAmount   = d.ActualAmount,
                DiscrepancyType = d.DiscrepancyType
            }).ToList()
        };
    }
}
