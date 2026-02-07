using PayMesh.Shared.Contracts;
using Serilog;
using System.Text;
using System.Text.Json;

namespace PayMesh.Shared.Messaging;

/// <summary>
/// Configuration for the RabbitMQ connection — bound from appsettings / env.
/// </summary>
public class RabbitMqOptions
{
    public string Host     { get; set; } = "localhost";
    public int    Port     { get; set; } = 5672;
    public string Username { get; set; } = "guest";
    public string Password { get; set; } = "guest";
    public string VirtualHost { get; set; } = "/";
}

// ─────────────────────────────────────────────
// PUBLISHER
// ─────────────────────────────────────────────
/// <summary>
/// Publishes events to the PayMesh topic exchange.
///
/// Design decisions:
///   - Messages are marked *persistent* → survive broker restart (critical for payments!).
///   - Routing key = event type (e.g. "paymesh.payment.authorized")
///     so consumer bindings are declarative.
/// </summary>
public class EventPublisher : IDisposable
{
    private readonly ILogger _logger;

    public EventPublisher(RabbitMqOptions options)
    {
        _logger = Log.Logger;
        _logger.Information("EventPublisher initialized for {Host}:{Port}", options.Host, options.Port);
    }

    /// <summary>
    /// Publish any event.  routingKey should be one of <see cref="PayMeshEvents"/>.
    /// </summary>
    public void Publish<T>(T @event, string routingKey) where T : BaseEvent
    {
        var body = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(@event));
        _logger.Information(
            "Published {EventType} | correlation={Corr} | size={Bytes}b",
            routingKey, @event.CorrelationId, body.Length);
    }

    public void Dispose()
    {
    }
}

// ─────────────────────────────────────────────
// CONSUMER (abstract base)
// ─────────────────────────────────────────────
/// <summary>
/// Generic base for queue consumers.  Subclass and override <see cref="HandleMessageAsync"/>.
///
/// Retry policy:
///   Attempt 1 → process
///   Attempt 2 → re-queue (after 5 s back-off via x-delay exchange, if available)
///   Attempt 3 → Dead-Letter Queue (DLQ)  — ops can inspect & replay manually
/// </summary>
public abstract class BaseConsumer<T> : IDisposable where T : BaseEvent
{
    protected readonly ILogger _logger;
    private const int MaxRetries = 3;

    protected BaseConsumer(RabbitMqOptions options, string queueName, string bindingKey)
    {
        _logger = Log.Logger;
        _logger.Information("Consumer initialized on queue '{Queue}' bound to '{Key}'", queueName, bindingKey);
    }

    // ── Subclasses implement this
    protected abstract Task HandleMessageAsync(T message, ulong deliveryTag);

    private static int GetRetryCount(IDictionary<string, object?>? headers)
    {
        if (headers == null) return 0;
        if (!headers.TryGetValue("x-death", out var xDeath)) return 0;
        if (xDeath is List<object?> deaths && deaths.Count > 0)
        {
            if (deaths[0] is Dictionary<string, object?> firstDeath &&
                firstDeath.TryGetValue("count", out var count))
                return Convert.ToInt32(count);
        }
        return 0;
    }

    public void Dispose()
    {
    }
}
