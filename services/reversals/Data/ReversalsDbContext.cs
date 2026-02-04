using Microsoft.EntityFrameworkCore;
using PayMesh.Reversals.Models;

namespace PayMesh.Reversals.Data;

public class ReversalsDbContext : DbContext
{
    public DbSet<Reversal> Reversals { get; set; }

    public ReversalsDbContext(DbContextOptions<ReversalsDbContext> options) : base(options) { }

    protected override void OnModelCreating(ModelBuilder mb)
    {
        base.OnModelCreating(mb);

        mb.Entity<Reversal>(e =>
        {
            e.HasKey(r => r.Id);

            e.HasIndex(r => r.IdempotencyKey)
             .IsUnique()
             .HasName("ix_reversals_idempotency_key");

            e.HasIndex(r => r.OriginalPaymentId)
             .HasName("ix_reversals_original_payment_id");

            e.HasIndex(r => new { r.Status, r.CreatedAt })
             .HasName("ix_reversals_status_created");

            e.Property(r => r.Status)   .HasConversion<string>();
            e.Property(r => r.Currency) .HasConversion<string>();

            e.Property(r => r.CreatedAt).HasDefaultValueSql("NOW()");
            e.Property(r => r.UpdatedAt).HasDefaultValueSql("NOW()");
        });
    }
}
