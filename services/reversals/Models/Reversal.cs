using Microsoft.EntityFrameworkCore;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using PayMesh.Shared.Contracts;

namespace PayMesh.Reversals.Models;

public class Reversal
{
    [Key]
    public Guid Id { get; set; }

    [Required]
    public Guid OriginalPaymentId { get; set; }

    [Required]
    [MaxLength(36)]
    public string MerchantId { get; set; } = string.Empty;

    [Required]
    [Column(TypeName = "decimal(19,4)")]
    public decimal AmountRequested { get; set; }

    [Column(TypeName = "decimal(19,4)")]
    public decimal AmountReversed { get; set; }

    [Required]
    public Currency Currency { get; set; } = Currency.ZAR;

    [Required]
    public ReversalStatus Status { get; set; } = ReversalStatus.Pending;

    [MaxLength(256)]
    public string? Reason { get; set; }

    [MaxLength(64)]
    public string? InitiatedBy { get; set; }

    [Required]
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    public DateTimeOffset? UpdatedAt { get; set; }

    public DateTimeOffset? ProcessedAt { get; set; }

    public DateTimeOffset? ExpiresAt { get; set; }

    [ConcurrencyCheck]
    public int Version { get; set; } = 1;

    [MaxLength(36)]
    public string? ReferenceId { get; set; }

    [MaxLength(128)]
    public string? IdempotencyKey { get; set; }

    public string? BankReference { get; set; }
    public string? ErrorCode { get; set; }
    public string? ErrorMessage { get; set; }

    public Guid CorrelationId { get; set; }

    public class ReversalConfiguration
    {
        public static void Configure(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Reversal>()
                .HasIndex(r => new { r.OriginalPaymentId, r.Status });

            modelBuilder.Entity<Reversal>()
                .HasIndex(r => new { r.MerchantId, r.CreatedAt });
        }
    }
}
