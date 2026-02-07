using PayMesh.Reconciliation.Data;
using PayMesh.Shared.Contracts;
using PayMesh.Shared.Messaging;
using Serilog;

namespace PayMesh.Reconciliation.Services;

/// <summary>
/// Consumes reconciliation-related events from the RabbitMQ paymesh.reconciliation queue.
/// Listens for payments, settlements, and reversals to build the internal ledger.
/// Triggers on scheduled intervals or manual requests to match against bank statements.
/// </summary>
public class ReconciliationEventConsumer : BaseConsumer<BaseEvent>
{
    private readonly ReconciliationDbContext _db;
    private readonly Serilog.ILogger _logger;

    public ReconciliationEventConsumer(
        RabbitMqOptions options,
        ReconciliationDbContext db)
        : base(options, PayMeshQueues.ReconciliationQueue, "paymesh.reconciliation.*")
    {
        _db     = db;
        _logger = Log.Logger;
    }

    protected override async Task HandleMessageAsync(BaseEvent message, ulong deliveryTag)
    {
        _logger.Information(
            "Reconciliation consumer processing event | eventType={Type} | eventId={EventId}",
            message.GetType().Name, message.EventId);

        if (message is PaymentAuthorizationResponse paymentEvent)
        {
            await HandlePaymentEvent(paymentEvent);
        }
        else if (message is SettlementCompletedEvent settlementEvent)
        {
            await HandleSettlementEvent(settlementEvent);
        }
        else if (message is ReversalCompletedEvent reversalEvent)
        {
            await HandleReversalEvent(reversalEvent);
        }

        await Task.CompletedTask;
    }

    private async Task HandlePaymentEvent(PaymentAuthorizationResponse @event)
    {
        _logger.Information(
            "Payment event logged for reconciliation | paymentId={PaymentId} | status={Status}",
            @event.PaymentId, @event.Status);

        // In production: materializes event into a ledger entry for matching
        await Task.CompletedTask;
    }

    private async Task HandleSettlementEvent(SettlementCompletedEvent @event)
    {
        _logger.Information(
            "Settlement event logged | settlementId={SettlementId} | status={Status}",
            @event.SettlementId, @event.Status);

        // In production: updates ledger with settlement reference for bank matching
        await Task.CompletedTask;
    }

    private async Task HandleReversalEvent(ReversalCompletedEvent @event)
    {
        _logger.Information(
            "Reversal event logged | reversalId={ReversalId} | amount={Amount}",
            @event.ReversalId, @event.AmountReversed);

        // In production: records refund in ledger for bank statement matching
        await Task.CompletedTask;
    }
}
