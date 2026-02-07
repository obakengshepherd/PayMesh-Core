using PayMesh.Settlements.Data;
using PayMesh.Settlements.Models;
using PayMesh.Shared.Contracts;
using PayMesh.Shared.Messaging;
using Microsoft.EntityFrameworkCore;
using Serilog;

namespace PayMesh.Settlements.Services;

/// <summary>
/// Settlement orchestrator.
///
/// Two entry paths:
///   A) HTTP POST /settlements  — explicit batch settlement (merchant-triggered or cron job).
///   B) RabbitMQ consumer       — auto-collects authorized payments for daily sweep.
///
/// Fee model (simplified):
///   Interchange: 1.5% of TotalAmount  (would be tier-based in production)
///   Platform fee: 0.3% of TotalAmount
/// </summary>
public class SettlementService
{
    private readonly SettlementsDbContext _db;
    private readonly EventPublisher     _publisher;
    private readonly Serilog.ILogger    _logger;

    private const double InterchangeRate = 0.015;   // 1.5 %
    private const double PlatformRate    = 0.003;   // 0.3 %

    public SettlementService(SettlementsDbContext db, EventPublisher publisher)
    {
        _db        = db;
        _publisher = publisher;
        _logger    = Log.Logger;
    }

    public async Task<SettlementCompletedEvent> SettleAsync(SettlementRequest request)
    {
        _logger.Information(
            "Settlement requested | merchant={M} | payments={Count} | amount={Amt}",
            request.MerchantId, request.PaymentIds.Count, request.TotalAmount);

        // ── Idempotency (DB-layer)
        var existing = await _db.Settlements
            .FirstOrDefaultAsync(s => s.IdempotencyKey == request.IdempotencyKey);
        if (existing != null)
        {
            _logger.Information("Idempotent replay for settlement {Key}", request.IdempotencyKey);
            return BuildCompletedEvent(existing);
        }

        // ── Compute fees
        var fee       = Math.Round(request.TotalAmount * (decimal)(InterchangeRate + PlatformRate), 2);
        var netAmount = request.TotalAmount - fee;

        // ── Persist PENDING
        var settlement = new Settlement
        {
            Id              = request.SettlementId,
            IdempotencyKey  = request.IdempotencyKey,
            MerchantId      = request.MerchantId,
            PaymentIds      = request.PaymentIds,
            TotalAmount     = request.TotalAmount,
            Currency        = request.Currency,
            FeeAmount       = fee,
            NetAmount       = netAmount,
            Status          = SettlementStatus.Pending,
            CorrelationId   = request.CorrelationId
        };

        _db.Settlements.Add(settlement);
        await _db.SaveChangesAsync();

        // ── Transition → Processing
        settlement.Status    = SettlementStatus.Processing;
        settlement.UpdatedAt = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync();

        // ── Simulate bank settlement call
        try
        {
            var (success, bankRef) = await SimulateBankSettlementAsync(settlement);

            if (success)
            {
                settlement.Status         = SettlementStatus.Completed;
                settlement.BankReference  = bankRef;
            }
            else
            {
                settlement.Status        = SettlementStatus.Failed;
                settlement.ErrorCode     = "BANK_REJECTION";
                settlement.ErrorMessage  = "Bank rejected settlement batch.";
            }
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Bank call failed for settlement {Id}", settlement.Id);
            settlement.Status        = SettlementStatus.Failed;
            settlement.ErrorCode     = "BANK_UNREACHABLE";
            settlement.ErrorMessage  = ex.Message;
        }

        settlement.UpdatedAt = DateTimeOffset.UtcNow;
        settlement.Version++;
        await _db.SaveChangesAsync();

        var completedEvent = BuildCompletedEvent(settlement);
        _publisher.Publish(completedEvent,
            settlement.Status == SettlementStatus.Completed
                ? PayMeshEvents.SettlementCompleted
                : PayMeshEvents.PaymentFailed);

        _logger.Information("Settlement {Id} → {Status}", settlement.Id, settlement.Status);
        return completedEvent;
    }

    public async Task<Settlement?> GetSettlementAsync(Guid id) =>
        await _db.Settlements.FirstOrDefaultAsync(s => s.Id == id);

    public async Task<(List<Settlement> Items, int Total)> ListSettlementsAsync(
        string merchantId, int page, int pageSize)
    {
        var query = _db.Settlements.Where(s => s.MerchantId == merchantId);
        var total = await query.CountAsync();
        var items = await query
            .OrderByDescending(s => s.CreatedAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync();
        return (items, total);
    }

    // ── Simulate bank (95% success)
    private static async Task<(bool, string?)> SimulateBankSettlementAsync(Settlement s)
    {
        await Task.Delay(Random.Shared.Next(100, 400));
        if (Random.Shared.NextDouble() <= 0.95)
            return (true, $"BANK-{s.Id.ToString("N")[..10].ToUpper()}-{DateTimeOffset.UtcNow:yyyyMMdd}");
        return (false, null);
    }

    private static SettlementCompletedEvent BuildCompletedEvent(Settlement s) => new()
    {
        SettlementId  = s.Id,
        Status        = s.Status,
        BankReference = s.BankReference,
        AmountSettled = s.NetAmount,
        ErrorCode     = s.ErrorCode,
        ErrorMessage  = s.ErrorMessage
    };
}
