using PayMesh.Reversals.Data;
using PayMesh.Shared.Contracts;
using PayMesh.Shared.Messaging;
using Serilog;

namespace PayMesh.Reversals.Services;

/// <summary>
/// Consumes reversal-related events from the RabbitMQ paymesh.reversals queue.
/// Listens for settlement completions and reconciliation events that may trigger reversals.
/// </summary>
public class ReversalEventConsumer : BaseConsumer<BaseEvent>
{
    private readonly ReversalsDbContext _db;
    private readonly Serilog.ILogger _logger;

    public ReversalEventConsumer(
        RabbitMqOptions options,
        ReversalsDbContext db)
        : base(options, PayMeshQueues.ReversalsQueue, "paymesh.reversal.*")
    {
        _db     = db;
        _logger = Log.Logger;
    }

    protected override async Task HandleMessageAsync(BaseEvent message, ulong deliveryTag)
    {
        _logger.Information(
            "Reversal consumer processing event | eventType={Type} | eventId={EventId}",
            message.GetType().Name, message.EventId);

        if (message is SettlementCompletedEvent settlementEvent)
        {
            await HandleSettlementCompleted(settlementEvent);
        }
        else if (message is ReconciliationResult reconciliationEvent)
        {
            await HandleReconciliationResult(reconciliationEvent);
        }

        await Task.CompletedTask;
    }

    private async Task HandleSettlementCompleted(SettlementCompletedEvent @event)
    {
        _logger.Information(
            "Settlement completed | settlementId={SettlementId}",
            @event.SettlementId);

        // In production: if settlement fails after reversals, may need to re-reverse
        await Task.CompletedTask;
    }

    private async Task HandleReconciliationResult(ReconciliationResult @event)
    {
        _logger.Information(
            "Reconciliation result received | discrepancies={Count}",
            @event.DiscrepancyCount);

        // In production: analyze discrepancies and initiate correction reversals if needed
        await Task.CompletedTask;
    }
}
