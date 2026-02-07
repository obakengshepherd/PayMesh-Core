using PayMesh.Settlements.Data;
using PayMesh.Shared.Contracts;
using PayMesh.Shared.Messaging;
using Serilog;

namespace PayMesh.Settlements.Services;

/// <summary>
/// Consumes settlement-related events from the RabbitMQ paymesh.settlements queue.
/// Triggers on authorized payments and reconciliation events.
/// In production, this would implement automatic netting logic and scheduled settlement runs.
/// </summary>
public class SettlementEventConsumer : BaseConsumer<BaseEvent>
{
    private readonly SettlementsDbContext _db;
    private readonly SettlementService _service;
    private readonly new Serilog.ILogger _logger;

    public SettlementEventConsumer(
        RabbitMqOptions options,
        SettlementsDbContext db,
        SettlementService service)
        : base(options, PayMeshQueues.SettlementsQueue, "paymesh.settlement.*")
    {
        _db      = db;
        _service = service;
        _logger  = Log.Logger;
    }

    protected override async Task HandleMessageAsync(BaseEvent message, ulong deliveryTag)
    {
        _logger.Information(
            "Settlement consumer processing event | eventType={Type} | eventId={EventId}",
            message.GetType().Name, message.EventId);

        if (message is PaymentAuthorizationResponse paymentAuth)
        {
            await HandlePaymentAuthorized(paymentAuth);
        }
        else if (message is ReversalCompletedEvent reversal)
        {
            await HandleReversalCompleted(reversal);
        }
        else if (message is ReconciliationResult recon)
        {
            await HandleReconciliationFailed(recon);
        }

        await Task.CompletedTask;
    }

    private async Task HandlePaymentAuthorized(PaymentAuthorizationResponse @event)
    {
        _logger.Information(
            "Payment authorized | paymentId={PaymentId} | amount={Amount}",
            @event.PaymentId, @event.AuthorizationCode);

        // In production: accumulate for automated batch settlement runs
        // For now, just log
        await Task.CompletedTask;
    }

    private async Task HandleReversalCompleted(ReversalCompletedEvent @event)
    {
        _logger.Information(
            "Reversal completed | amount={Amount} deducted from settlement",
            @event.AmountReversed);

        // In production: adjust settlement batch calculations
        await Task.CompletedTask;
    }

    private async Task HandleReconciliationFailed(ReconciliationResult @event)
    {
        if (@event.DiscrepancyCount > 0)
        {
            _logger.Warning(
                "Reconciliation discrepancies detected | count={Count} | amount={Amount}",
                @event.DiscrepancyCount, @event.DiscrepancyAmount);
            // Alerting / escalation
        }
        await Task.CompletedTask;
    }
}
