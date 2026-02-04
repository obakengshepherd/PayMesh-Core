using PayMesh.Shared.Contracts;

namespace PayMesh.Shared.Contracts;

// ─────────────────────────────────────────────
// BASE — every envelope carries a correlation ID
// and a timestamp for distributed tracing.
// ─────────────────────────────────────────────
public abstract class BaseEvent
{
    public Guid   CorrelationId { get; set; } = Guid.NewGuid();
    public Guid   EventId       { get; set; } = Guid.NewGuid();
    public DateTimeOffset Timestamp { get; set; } = DateTimeOffset.UtcNow;
    public string Source         { get; set; } = string.Empty;   // originating service name
}

// ─────────────────────────────────────────────
// PAYMENT AUTHORIZATION
// ─────────────────────────────────────────────
public class PaymentAuthorizationRequest : BaseEvent
{
    public Guid          PaymentId     { get; set; }
    public string        MerchantId    { get; set; } = string.Empty;
    public string        CustomerId    { get; set; } = string.Empty;
    public decimal       Amount        { get; set; }
    public Currency      Currency      { get; set; }
    public PaymentMethod Method        { get; set; }
    public string?       Description   { get; set; }
    public string        IdempotencyKey { get; set; } = string.Empty;  // client-supplied
    public Dictionary<string, string> Metadata { get; set; } = new();
}

public class PaymentAuthorizationResponse : BaseEvent
{
    public Guid          PaymentId       { get; set; }
    public PaymentStatus Status          { get; set; }
    public string?       AuthorizationCode { get; set; }
    public string?       ErrorCode       { get; set; }
    public string?       ErrorMessage    { get; set; }
    public DateTimeOffset? ExpiresAt     { get; set; }   // auth codes expire (typically 24 h)
}

// ─────────────────────────────────────────────
// SETTLEMENT
// ─────────────────────────────────────────────
public class SettlementRequest : BaseEvent
{
    public Guid             SettlementId  { get; set; }
    public List<Guid>       PaymentIds    { get; set; } = new();   // batch
    public string           MerchantId    { get; set; } = string.Empty;
    public decimal          TotalAmount   { get; set; }
    public Currency         Currency      { get; set; }
    public string           IdempotencyKey { get; set; } = string.Empty;
}

public class SettlementCompletedEvent : BaseEvent
{
    public Guid             SettlementId  { get; set; }
    public SettlementStatus Status        { get; set; }
    public string?          BankReference { get; set; }
    public decimal          AmountSettled { get; set; }
    public string?          ErrorCode     { get; set; }
    public string?          ErrorMessage  { get; set; }
}

// ─────────────────────────────────────────────
// REVERSAL
// ─────────────────────────────────────────────
public class ReversalRequest : BaseEvent
{
    public Guid    ReversalId     { get; set; }
    public Guid    OriginalPaymentId { get; set; }
    public decimal Amount         { get; set; }   // partial reversals supported
    public string  Reason         { get; set; } = string.Empty;
    public string  IdempotencyKey { get; set; } = string.Empty;
    public string  InitiatedBy    { get; set; } = string.Empty;   // operator / system
}

public class ReversalCompletedEvent : BaseEvent
{
    public Guid           ReversalId     { get; set; }
    public Guid           OriginalPaymentId { get; set; }
    public ReversalStatus Status         { get; set; }
    public decimal        AmountReversed { get; set; }
    public string?        BankReference  { get; set; }
    public string?        ErrorCode      { get; set; }
}

// ─────────────────────────────────────────────
// RECONCILIATION
// ─────────────────────────────────────────────
public class ReconciliationRequest : BaseEvent
{
    public Guid              ReconciliationId { get; set; }
    public DateTimeOffset    PeriodStart      { get; set; }
    public DateTimeOffset    PeriodEnd        { get; set; }
    public string            MerchantId       { get; set; } = string.Empty;
    public string            IdempotencyKey   { get; set; } = string.Empty;
}

public class ReconciliationResult : BaseEvent
{
    public Guid                  ReconciliationId { get; set; }
    public ReconciliationStatus  Status           { get; set; }
    public int                   TotalRecords     { get; set; }
    public int                   MatchedRecords   { get; set; }
    public int                   DiscrepancyCount { get; set; }
    public decimal               DiscrepancyAmount { get; set; }
    public List<DiscrepancyDetail> Discrepancies  { get; set; } = new();
}

public class DiscrepancyDetail
{
    public Guid    PaymentId       { get; set; }
    public decimal ExpectedAmount  { get; set; }
    public decimal ActualAmount    { get; set; }
    public string  DiscrepancyType { get; set; } = string.Empty;   // MISSING | AMOUNT_MISMATCH | STATUS_MISMATCH
}

// ─────────────────────────────────────────────
// GENERIC API ENVELOPE — wraps every HTTP response
// ─────────────────────────────────────────────
public class ApiResponse<T>
{
    public bool   Success { get; set; }
    public T?     Data    { get; set; }
    public string? Error  { get; set; }
    public string? TraceId { get; set; }   // maps to CorrelationId
    public int    StatusCode { get; set; }
}
