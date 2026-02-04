using Microsoft.EntityFrameworkCore;
using PayMesh.Payments.Models;

namespace PayMesh.Payments.Data;

public class PaymentsDbContext : DbContext
{
    public DbSet<Payment> Payments { get; set; }

    public PaymentsDbContext(DbContextOptions<PaymentsDbContext> options) : base(options) { }

    protected override void OnModelCreating(ModelBuilder mb)
    {
        base.OnModelCreating(mb);

        mb.Entity<Payment>(e =>
        {
            e.HasKey(p => p.Id);

            // ── Unique constraint on IdempotencyKey — second line of defence after middleware
            e.HasIndex(p => p.IdempotencyKey)
             .IsUnique()
             .HasName("ix_payments_idempotency_key");

            // ── Composite index for settlement / reconciliation read patterns
            e.HasIndex(p => new { p.MerchantId, p.Status, p.CreatedAt })
             .HasName("ix_payments_merchant_status_created");

            // ── JSON column for flexible metadata (Npgsql native JSONB)
            e.Property(p => p.Metadata)
             .HasColumnType("jsonb")
             .HasDefaultValue(new Dictionary<string, string>());

            // ── Enum stored as text for readability in DB / migrations
            e.Property(p => p.Status)
             .HasConversion<string>();
            e.Property(p => p.Currency)
             .HasConversion<string>();
            e.Property(p => p.Method)
             .HasConversion<string>();

            // ── Ensure timestamps are always UTC
            e.Property(p => p.CreatedAt)
             .HasDefaultValueSql("NOW()");
            e.Property(p => p.UpdatedAt)
             .HasDefaultValueSql("NOW()");
        });
    }
}
