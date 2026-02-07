using Microsoft.EntityFrameworkCore;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.Text.Json;
using PayMesh.Shared.Contracts;

namespace PayMesh.Payments.Models;

public class Payment
{
    [Key]
    public Guid Id { get; set; }

    [Required]
    [MaxLength(36)]
    public string MerchantId { get; set; } = string.Empty;

    [Required]
    [MaxLength(36)]
    public string CustomerId { get; set; } = string.Empty;

    [Required]
    [Column(TypeName = "decimal(19,4)")]
    public decimal Amount { get; set; }

    [Required]
    public Currency Currency { get; set; } = Currency.USD;

    [Required]
    public PaymentStatus Status { get; set; } = PaymentStatus.Pending;

    [Required]
    public PaymentMethod Method { get; set; } = PaymentMethod.CardPayment;

    [MaxLength(256)]
    public string? Description { get; set; }

    [Required]
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    public DateTimeOffset? UpdatedAt { get; set; }

    [ConcurrencyCheck]
    public int Version { get; set; } = 1;

    [MaxLength(128)]
    public string? IdempotencyKey { get; set; }

    // Correlation for tracing
    public Guid CorrelationId { get; set; }

    // Authorization fields
    [MaxLength(64)]
    public string? AuthorizationCode { get; set; }
    public DateTimeOffset? AuthorizedAt { get; set; }
    public DateTimeOffset? AuthExpiry { get; set; }

    // Error reporting
    [MaxLength(64)]
    public string? ErrorCode { get; set; }
    [MaxLength(512)]
    public string? ErrorMessage { get; set; }

    // Metadata stored as JSON in DB
    [Column(TypeName = "text")]
    public string? MetadataJson { get; set; }

    [NotMapped]
    public Dictionary<string,string> Metadata
    {
        get => string.IsNullOrEmpty(MetadataJson) ? new() : JsonSerializer.Deserialize<Dictionary<string,string>>(MetadataJson)!;
        set => MetadataJson = JsonSerializer.Serialize(value ?? new Dictionary<string,string>());
    }

    public class PaymentConfiguration
    {
        public static void Configure(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Payment>()
                .HasIndex(p => new { p.IdempotencyKey })
                .IsUnique();

            modelBuilder.Entity<Payment>()
                .HasIndex(p => new { p.MerchantId, p.Status, p.CreatedAt });
        }
    }
}
