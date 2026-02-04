using PayMesh.Shared.Contracts;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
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
    public string VHost    { get; set; } = "/";
}

// ─────────────────────────────────────────────
// PUBLISHER
// ─────────────────────────────────────────────
/// <summary>
/// Publishes events to the PayMesh topic exchange.
///
/// Design decisions:
///   - Uses a single persistent channel (fine for producer-only services).
///   - Messages are marked *persistent* → survive broker restart (critical for payments!).
///   - Routing key = event type (e.g. "paymesh.payment.authorized")
///     so consumer bindings are declarative.
/// </summary>
public class EventPublisher : IDisposable
{
    private readonly IConnection _connection;
    private readonly IChannel    _channel;
    private readonly ILogger     _logger;

    public EventPublisher(RabbitMqOptions options)
    {
        _logger = Log.Logger;

        var factory = new ConnectionFactory
        {
            HostName = options.Host,
            Port     = options.Port,
            UserName = options.Username,
            Password = options.Password,
            VHost    = options.VHost,
            // Heartbeat keeps the TCP connection alive through firewalls
            RequestedHeartbeat = TimeSpan.FromSeconds(60)
        };

        _connection = factory.CreateConnection($"PayMesh-Publisher-{Environment.MachineName}");
        _channel    = _connection.CreateChannel();

        // Declare the topic exchange — idempotent, safe to call on every startup
        _channel.ExchangeDeclare(
            exchange:     PayMeshQueues.Exchange,
            exchangeType: "topic",
            durable:      true,
            autoDelete:   false);

        _logger.Information("EventPublisher connected to {Host}:{Port}", options.Host, options.Port);
    }

    /// <summary>
    /// Publish any event.  routingKey should be one of <see cref="PayMeshEvents"/>.
    /// </summary>
    public void Publish<T>(T @event, string routingKey) where T : BaseEvent
    {
        var body       = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(@event));
        var properties = _channel.CreateBasicProperties();
        properties.DeliveryMode   = 2;                          // persistent
        properties.ContentType    = "application/json";
        properties.CorrelationId  = @event.CorrelationId.ToString();
        properties.MessageId      = @event.EventId.ToString();
        properties.Timestamp      = new AmqpTimestamp(DateTimeOffset.UtcNow);
        properties.Headers        = new Dictionary<string, object>
        {
            ["source"]     = @event.Source,
            ["event-type"] = routingKey
        };

        _channel.BasicPublish(
            exchange:   PayMeshQueues.Exchange,
            routingKey: routingKey,
            basicProperties: properties,
            body:       body);

        _logger.Information(
            "Published {EventType} | correlation={Corr} | size={Bytes}b",
            routingKey, @event.CorrelationId, body.Length);
    }

    public void Dispose()
    {
        _channel?.Close();
        _connection?.Close();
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
///
/// The retry count is tracked via the x-death header that RabbitMQ adds automatically
/// when a message is NACK'd and re-queued.
/// </summary>
public abstract class BaseConsumer<T> : IDisposable where T : BaseEvent
{
    protected readonly IConnection _connection;
    protected readonly IChannel    _channel;
    protected readonly ILogger     _logger;

    private const int MaxRetries = 3;

    protected BaseConsumer(RabbitMqOptions options, string queueName, string bindingKey)
    {
        _logger = Log.Logger;

        var factory = new ConnectionFactory
        {
            HostName          = options.Host,
            Port              = options.Port,
            UserName          = options.Username,
            Password          = options.Password,
            VHost             = options.VHost,
            RequestedHeartbeat = TimeSpan.FromSeconds(60),
            // Automatic recovery reconnects after broker blips — critical for HA
            AutomaticRecoveryEnabled   = true,
            NetworkRecoveryInterval    = TimeSpan.FromSeconds(10)
        };

        _connection = factory.CreateConnection($"PayMesh-Consumer-{queueName}-{Environment.MachineName}");
        _channel    = _connection.CreateChannel();

        // Exchange (must match publisher)
        _channel.ExchangeDeclare(
            exchange: PayMeshQueues.Exchange, exchangeType: "topic", durable: true);

        // Dead-letter exchange + queue
        _channel.ExchangeDeclare(
            exchange: PayMeshQueues.DeadLetterExchange, exchangeType: "topic", durable: true);

        _channel.QueueDeclare(
            queue:      PayMeshQueues.DeadLetterQueue,
            durable:    true,
            exclusive:  false,
            autoDelete: false);

        // Main queue — with DLX argument so failed messages land in the DLQ
        _channel.QueueDeclare(
            queue:      queueName,
            durable:    true,
            exclusive:  false,
            autoDelete: false,
            arguments:  new Dictionary<string, object>
            {
                ["x-dead-letter-exchange"] = PayMeshQueues.DeadLetterExchange,
                ["x-dead-letter-routing-key"] = $"dlq.{queueName}"
            });

        _channel.QueueBind(queueName, PayMeshQueues.Exchange, bindingKey);
        _channel.QueueBind(PayMeshQueues.DeadLetterQueue, PayMeshQueues.DeadLetterExchange, $"dlq.{queueName}");

        // Prefetch = 1 → fair dispatch, process one at a time per consumer instance
        _channel.BasicQos(prefetchCount: 1);

        // Wire up the delivery callback
        var consumer = new AsyncEventingBasicConsumer(_channel);
        consumer.Received += async (_, ea) => await OnDelivered(ea);
        _channel.BasicConsume(queue: queueName, autoAck: false, consumer: consumer);

        _logger.Information("Consumer started on queue '{Queue}' bound to '{Key}'", queueName, bindingKey);
    }

    // ── Subclasses implement this
    protected abstract Task HandleMessageAsync(T message, ulong deliveryTag);

    private async Task OnDelivered(BasicDeliverEventArgs ea)
    {
        var correlationId = ea.BasicProperties.CorrelationId ?? "unknown";
        var retryCount    = GetRetryCount(ea.Headers);

        _logger.Information(
            "Received message | correlation={Corr} | attempt={Attempt}",
            correlationId, retryCount + 1);

        try
        {
            var body    = Encoding.UTF8.GetString(ea.Body.Span);
            var message = JsonSerializer.Deserialize<T>(body)
                          ?? throw new Exception("Deserialization returned null.");

            await HandleMessageAsync(message, ea.DeliveryTag);

            _channel.BasicAck(deliveryTag: ea.DeliveryTag, multiple: false);
        }
        catch (Exception ex)
        {
            _logger.Error(ex,
                "Error processing message | correlation={Corr} | attempt={Attempt}",
                correlationId, retryCount + 1);

            if (retryCount >= MaxRetries - 1)
            {
                // ── Max retries exceeded → NACK without re-queue → DLX picks it up
                _logger.Warning(
                    "Message dead-lettered after {Max} attempts | correlation={Corr}",
                    MaxRetries, correlationId);
                _channel.BasicNack(deliveryTag: ea.DeliveryTag, multiple: false, requeue: false);
            }
            else
            {
                // ── Re-queue for retry (RabbitMQ will increment x-death count)
                _channel.BasicNack(deliveryTag: ea.DeliveryTag, multiple: false, requeue: true);
            }
        }
    }

    private static int GetRetryCount(IDictionary<string, object>? headers)
    {
        if (headers == null) return 0;
        if (!headers.TryGetValue("x-death", out var xDeath)) return 0;
        if (xDeath is List<object> deaths && deaths.Count > 0)
        {
            if (deaths[0] is Dictionary<string, object> firstDeath &&
                firstDeath.TryGetValue("count", out var count))
                return Convert.ToInt32(count);
        }
        return 0;
    }

    public void Dispose()
    {
        _channel?.Close();
        _connection?.Close();
    }
}
