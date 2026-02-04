namespace PayMesh.Shared.Contracts;

/// <summary>
/// Master payment lifecycle states — every service references this single source of truth.
/// FSM: PENDING → AUTHORIZED → SETTLED | REVERSED | FAILED
/// </summary>
public enum PaymentStatus
{
    Pending,
    Authorized,
    Captured,
    Settled,
    Reversed,
    Failed,
    Reconciled
}

/// <summary>
/// Settlement batch states.
/// </summary>
public enum SettlementStatus
{
    Pending,
    Processing,
    Completed,
    Failed,
    Reconciled
}

/// <summary>
/// Reversal request states with PCI-DSS audit trail support.
/// </summary>
public enum ReversalStatus
{
    Pending,
    Processing,
    Completed,
    Failed,
    Expired
}

/// <summary>
/// Reconciliation run states.
/// </summary>
public enum ReconciliationStatus
{
    Pending,
    Running,
    Completed,
    HasDiscrepancies,
    Failed
}

/// <summary>
/// Supported South African and regional payment rails.
/// </summary>
public enum PaymentMethod
{
    BankTransfer,       // SA banking rail
    DebitOrder,         // NACHA-style recurring
    CardPayment,        // Visa / Mastercard
    EFT,                // Electronic Funds Transfer (SA-specific)
    Wallet,             // Digital wallet
    InstantPayment      // RealTime Payment (RTP) equivalent
}

/// <summary>
/// ISO 4217 subset — only currencies PayMesh currently supports.
/// </summary>
public enum Currency
{
    ZAR = 710,          // South African Rand
    USD = 840,          // US Dollar
    EUR = 978,          // Euro
    GBP = 826           // British Pound
}

/// <summary>
/// Typed event names for the RabbitMQ exchange topology.
/// Every producer/consumer pair binds on these — no magic strings anywhere.
/// </summary>
public static class PayMeshEvents
{
    public const string PaymentAuthorized   = "paymesh.payment.authorized";
    public const string PaymentFailed       = "paymesh.payment.failed";
    public const string SettlementRequested = "paymesh.settlement.requested";
    public const string SettlementCompleted = "paymesh.settlement.completed";
    public const string ReversalRequested   = "paymesh.reversal.requested";
    public const string ReversalCompleted   = "paymesh.reversal.completed";
    public const string ReconciliationTriggered = "paymesh.reconciliation.triggered";
    public const string HealthCheck         = "paymesh.internal.healthcheck";
}

/// <summary>
/// Exchange / queue topology constants — keeps infra config in sync with code.
/// </summary>
public static class PayMeshQueues
{
    public const string Exchange            = "paymesh.events";
    public const string PaymentsQueue       = "paymesh.payments";
    public const string SettlementsQueue    = "paymesh.settlements";
    public const string ReversalsQueue      = "paymesh.reversals";
    public const string ReconciliationQueue = "paymesh.reconciliation";
    public const string DeadLetterQueue     = "paymesh.dlq";
    public const string DeadLetterExchange  = "paymesh.dlx";
}
