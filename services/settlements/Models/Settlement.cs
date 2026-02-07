using Microsoft.EntityFrameworkCore;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.Text.Json;
using PayMesh.Shared.Contracts;

namespace PayMesh.Settlements.Models;

public class Settlement
{
    [Key]
    public Guid Id { get; set; }

    [Required]
    [MaxLength(36)]
    public string MerchantId { get; set; } = string.Empty;

    // Backing JSON column for payment ids
    [Column(TypeName = "text")]
    public string? PaymentIdsJson { get; set; }

    [NotMapped]
    public List<Guid> PaymentIds
    {
        get => string.IsNullOrEmpty(PaymentIdsJson) ? new() : JsonSerializer.Deserialize<List<Guid>>(PaymentIdsJson)!;
        set => PaymentIdsJson = JsonSerializer.Serialize(value ?? new List<Guid>());
    }

    [Required]
    [Column(TypeName = "decimal(19,4)")]
    public decimal TotalAmount { get; set; }

    [Required]
    public Currency Currency { get; set; } = Currency.USD;

    [MaxLength(128)]
    public string? IdempotencyKey { get; set; }

    [Column(TypeName = "decimal(19,4)")]
    public decimal FeeAmount { get; set; }

    [Column(TypeName = "decimal(19,4)")]
    public decimal NetAmount { get; set; }

    [Required]
    public SettlementStatus Status { get; set; } = SettlementStatus.Pending;

    public Guid CorrelationId { get; set; }

    public string? BankReference { get; set; }
    public string? ErrorCode { get; set; }
    public string? ErrorMessage { get; set; }

    [Required]
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    public DateTimeOffset? UpdatedAt { get; set; }

    public DateTimeOffset? SettledAt { get; set; }

    [ConcurrencyCheck]
    public int Version { get; set; } = 1;

    [MaxLength(256)]
    public string? Notes { get; set; }

    public class SettlementConfiguration
    {
        public static void Configure(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Settlement>()
                .HasIndex(s => new { s.MerchantId, s.Status, s.CreatedAt });
        }
    }
}
