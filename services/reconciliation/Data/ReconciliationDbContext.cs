using Microsoft.EntityFrameworkCore;
using PayMesh.Reconciliation.Models;

namespace PayMesh.Reconciliation.Data;

public class ReconciliationDbContext : DbContext
{
    public DbSet<ReconciliationRun>         ReconciliationRuns         { get; set; }
    public DbSet<ReconciliationDiscrepancy> ReconciliationDiscrepancies { get; set; }

    public ReconciliationDbContext(DbContextOptions<ReconciliationDbContext> options) : base(options) { }

    protected override void OnModelCreating(ModelBuilder mb)
    {
        base.OnModelCreating(mb);

        mb.Entity<ReconciliationRun>(e =>
        {
            e.HasKey(r => r.Id);
            e.HasIndex(r => r.IdempotencyKey).IsUnique().HasName("ix_recon_runs_idempotency_key");
            e.HasIndex(r => new { r.MerchantId, r.Status, r.CreatedAt }).HasName("ix_recon_runs_merchant_status");

            e.Property(r => r.Status).HasConversion<string>();
            e.Property(r => r.CreatedAt).HasDefaultValueSql("NOW()");
            e.Property(r => r.UpdatedAt).HasDefaultValueSql("NOW()");

            // Navigation: one run has many discrepancies
            e.HasMany<ReconciliationDiscrepancy>(r => null)  // anonymous nav
             .WithOne()
             .HasForeignKey<ReconciliationDiscrepancy>(d => d.ReconciliationRunId)
             .OnDelete(Microsoft.EntityFrameworkCore.DeleteBehavior.Cascade);
        });

        mb.Entity<ReconciliationDiscrepancy>(e =>
        {
            e.HasKey(d => d.Id);
            e.HasIndex(d => d.ReconciliationRunId).HasName("ix_recon_disc_run_id");
            e.HasIndex(d => d.PaymentId).HasName("ix_recon_disc_payment_id");
            e.HasIndex(d => new { d.Resolved, d.DiscrepancyType }).HasName("ix_recon_disc_resolved_type");

            e.Property(d => d.CreatedAt).HasDefaultValueSql("NOW()");
        });
    }
}
