using Microsoft.EntityFrameworkCore;
using PayMesh.Settlements.Models;

namespace PayMesh.Settlements.Data;

public class SettlementsDbContext : DbContext
{
    public DbSet<Settlement> Settlements { get; set; }

    public SettlementsDbContext(DbContextOptions<SettlementsDbContext> options) : base(options) { }

    protected override void OnModelCreating(ModelBuilder mb)
    {
        base.OnModelCreating(mb);

        mb.Entity<Settlement>(e =>
        {
            e.HasKey(s => s.Id);

            e.HasIndex(s => s.IdempotencyKey)
             .IsUnique()
             .HasName("ix_settlements_idempotency_key");

            e.HasIndex(s => new { s.MerchantId, s.Status, s.CreatedAt })
             .HasName("ix_settlements_merchant_status_created");

            // ── PaymentIds stored as PostgreSQL UUID[] (native array column)
            e.Property(s => s.PaymentIds)
             .HasColumnType("uuid[]");

            e.Property(s => s.Status)
             .HasConversion<string>();
            e.Property(s => s.Currency)
             .HasConversion<string>();

            e.Property(s => s.CreatedAt).HasDefaultValueSql("NOW()");
            e.Property(s => s.UpdatedAt).HasDefaultValueSql("NOW()");
        });
    }
}
