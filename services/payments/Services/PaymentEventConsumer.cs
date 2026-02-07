using PayMesh.Payments.Data;
using PayMesh.Shared.Contracts;
using PayMesh.Shared.Messaging;
using Serilog;

namespace PayMesh.Payments.Services;

/// <summary>
/// Consumes payment-related events from the RabbitMQ paymesh.payments queue.
/// Listens for settlement completions, reversals, and reconciliation events
/// that pertain to payments in this service.
/// </summary>
public class PaymentEventConsumer : BaseConsumer<BaseEvent>
{
    private readonly PaymentsDbContext _db;
    private readonly Serilog.ILogger _logger;

    public PaymentEventConsumer(
        RabbitMqOptions options,
        PaymentsDbContext db)
        : base(options, PayMeshQueues.PaymentsQueue, "paymesh.payment.*")
    {
        _db     = db;
        _logger = Log.Logger;
    }

    protected override async Task HandleMessageAsync(BaseEvent message, ulong deliveryTag)
    {
        _logger.Information(
            "Payment consumer processing event | eventType={Type} | eventId={EventId} | correlation={Corr}",
            message.GetType().Name, message.EventId, message.CorrelationId);

        // Handle specific event types
        if (message is SettlementCompletedEvent settlementEvent)
        {
            await HandleSettlementCompleted(settlementEvent);
        }
        else if (message is ReversalCompletedEvent reversalEvent)
        {
            await HandleReversalCompleted(reversalEvent);
        }
        else if (message is ReconciliationResult reconciliationResult)
        {
            await HandleReconciliationResult(reconciliationResult);
        }

        await Task.CompletedTask;
    }

    private async Task HandleSettlementCompleted(SettlementCompletedEvent @event)
    {
        _logger.Information(
            "Settlement completed | settlementId={SettlementId} | status={Status}",
            @event.SettlementId, @event.Status);

        // Store for audit trail if needed
        await Task.CompletedTask;
    }

    private async Task HandleReversalCompleted(ReversalCompletedEvent @event)
    {
        _logger.Information(
            "Reversal completed | reversalId={ReversalId} | originalPayment={PaymentId} | amount={Amount}",
            @event.ReversalId, @event.OriginalPaymentId, @event.AmountReversed);

        // Update payment status if tracking reversals at this level
        await Task.CompletedTask;
    }

    private async Task HandleReconciliationResult(ReconciliationResult @event)
    {
        _logger.Information(
            "Reconciliation completed | runId={RunId} | discrepancies={Count}",
            @event.ReconciliationId, @event.DiscrepancyCount);

        // Log for monitoring/alerting
        await Task.CompletedTask;
    }
}
