using PayMesh.Shared.Contracts;

namespace PayMesh.Payments.Models;

/// <summary>
/// Core payment entity.
///
/// Design notes:
///   - IdempotencyKey is UNIQUE-indexed → DB-level guarantee against duplicates
///     even if the middleware cache somehow misses.
///   - CreatedAt / UpdatedAt are UTC always; the app never stores local time.
///   - Version is an optimistic-concurrency stamp — EF Core throws on conflict,
///     so two services cannot silently overwrite each other's status update.
/// </summary>
[Microsoft.EntityFrameworkCore.Table("payments")]
public class Payment
{
    public Guid             Id               { get; set; } = Guid.NewGuid();
    public string           IdempotencyKey   { get; set; } = string.Empty;

    // ── Who / What
    public string           MerchantId       { get; set; } = string.Empty;
    public string           CustomerId       { get; set; } = string.Empty;
    public decimal          Amount           { get; set; }
    public Currency         Currency         { get; set; }
    public PaymentMethod    Method           { get; set; }
    public string?          Description      { get; set; }

    // ── State machine
    public PaymentStatus    Status           { get; set; } = PaymentStatus.Pending;
    public string?          AuthorizationCode { get; set; }
    public DateTimeOffset?  AuthorizedAt     { get; set; }
    public DateTimeOffset?  AuthExpiry       { get; set; }  // authorization codes expire

    // ── Error capture
    public string?          ErrorCode        { get; set; }
    public string?          ErrorMessage     { get; set; }

    // ── Audit trail (append-only in production; here stored inline for clarity)
    public DateTimeOffset   CreatedAt        { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset   UpdatedAt        { get; set; } = DateTimeOffset.UtcNow;

    // ── Optimistic concurrency
    [Microsoft.EntityFrameworkCore.ConcurrencyToken]
    public long             Version          { get; set; } = 0;

    // ── Correlation (links back to the originating event)
    public Guid?            CorrelationId    { get; set; }

    // ── Metadata (JSON column — flexible without schema migration)
    public Dictionary<string, string> Metadata { get; set; } = new();
}
