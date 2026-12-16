using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace Messaging.Consuming;

/// <summary>
/// Declares the service's queues and consumes its main queue with manual acknowledgements.
/// Success: ack. Failure: copy the message to the retry queue (it comes back after <see cref="RabbitMqOptions.RetryDelay"/>)
/// and ack the original; after <see cref="RabbitMqOptions.MaxDeliveryAttempts"/> tries, or at once for a
/// <see cref="PoisonMessageException"/>, copy it to the dead-letter queue instead.
/// </summary>
public sealed class RabbitMqConsumer(
    RabbitMqConnection connection,
    HandlerRegistry registry,
    IServiceScopeFactory scopes,
    IOptions<RabbitMqOptions> options,
    ILogger<RabbitMqConsumer> logger) : BackgroundService
{
    public const string RetryCountHeader = "x-retry-count";
    public const string LastErrorHeader = "x-last-error";
    public const string OriginalExchangeHeader = "x-original-exchange";
    public const string OriginalRoutingKeyHeader = "x-original-routing-key";
    private const int MaxHeaderErrorLength = 1000;

    private readonly RabbitMqOptions _options = options.Value;
    private IChannel? _channel;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (registry.All.Count == 0) return;

        // Keep trying until the broker is reachable; the service's HTTP API works meanwhile.
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await StartConsumingAsync(stoppingToken);
                return; // the client library keeps the consumer running and restores it after reconnecting
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                logger.LogWarning("Cannot start consuming {Queue}: {Error}. Retrying.",
                    QueueNames.Main(_options.ServiceName), ex.Message);
                await DisposeChannelAsync();
                try { await Task.Delay(_options.ReconnectDelay, stoppingToken); }
                catch (OperationCanceledException) { return; }
            }
        }
    }

    private async Task StartConsumingAsync(CancellationToken ct)
    {
        var conn = await connection.GetAsync(ct);
        var channel = await conn.CreateChannelAsync(
            new CreateChannelOptions(publisherConfirmationsEnabled: true, publisherConfirmationTrackingEnabled: true), ct);
        _channel = channel;

        await Topology.DeclareExchangesAsync(channel, ct);
        await Topology.DeclareServiceQueuesAsync(channel, _options.ServiceName,
            registry.All.Select(r => (r.Exchange, r.Name)), ct);
        await channel.BasicQosAsync(prefetchSize: 0, prefetchCount: _options.PrefetchCount, global: false, ct);

        var consumer = new AsyncEventingBasicConsumer(channel);
        consumer.ReceivedAsync += (_, delivery) => HandleDeliveryAsync(channel, delivery);
        await channel.BasicConsumeAsync(QueueNames.Main(_options.ServiceName), autoAck: false, consumer, ct);

        logger.LogInformation("Consuming {Queue} for {Names}.", QueueNames.Main(_options.ServiceName),
            string.Join(", ", registry.All.Select(r => r.Name)));
    }

    private async Task HandleDeliveryAsync(IChannel channel, BasicDeliverEventArgs delivery)
    {
        var props = delivery.BasicProperties;
        var name = props.Type ?? delivery.RoutingKey;
        var attempt = ReadRetryCount(props.Headers) + 1;
        var context = new MessageContext(ParseGuid(props.MessageId), ParseGuid(props.CorrelationId), attempt);

        using var logScope = logger.BeginScope(new Dictionary<string, object>
        {
            ["MessageName"] = name, ["MessageId"] = context.MessageId, ["CorrelationId"] = context.CorrelationId,
        });

        try
        {
            if (!registry.TryGet(name, out var registration))
                throw new PoisonMessageException($"No handler for message '{name}'.");

            await using (var scope = scopes.CreateAsyncScope())
            {
                await registration.Dispatch(scope.ServiceProvider, delivery.Body, context, delivery.CancellationToken);
            }

            await channel.BasicAckAsync(delivery.DeliveryTag, multiple: false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !delivery.CancellationToken.IsCancellationRequested)
        {
            var poison = ex is PoisonMessageException;
            var giveUp = poison || attempt >= _options.MaxDeliveryAttempts;
            var target = giveUp ? QueueNames.DeadLetter(_options.ServiceName) : QueueNames.Retry(_options.ServiceName);

            if (giveUp)
                logger.LogError(ex, "{Name} failed on attempt {Attempt}{Reason}; moved to {Queue}.",
                    name, attempt, poison ? " (cannot succeed)" : " (last attempt)", target);
            else
                logger.LogWarning(ex, "{Name} failed on attempt {Attempt}; retrying in {Delay}.",
                    name, attempt, _options.RetryDelay);

            // Copy first, then ack: a crash in between delivers the message twice, never zero times.
            // If the copy fails, the message is not acked and the broker delivers it again.
            await RepublishAsync(channel, delivery, target, attempt, ex, retry: !giveUp);
            await channel.BasicAckAsync(delivery.DeliveryTag, multiple: false);
        }
    }

    private async Task RepublishAsync(
        IChannel channel, BasicDeliverEventArgs delivery, string queue, int attempt, Exception error, bool retry)
    {
        var headers = new Dictionary<string, object?>(delivery.BasicProperties.Headers ?? new Dictionary<string, object?>())
        {
            [RetryCountHeader] = attempt,
            [LastErrorHeader] = Truncate($"{error.GetType().Name}: {error.Message}"),
        };
        // Only on the first failure: a retried message arrives again from the retry queue with the queue name as key.
        headers.TryAdd(OriginalExchangeHeader, delivery.Exchange);
        headers.TryAdd(OriginalRoutingKeyHeader, delivery.RoutingKey);

        var properties = new BasicProperties(delivery.BasicProperties)
        {
            Headers = headers,
            // Per-message TTL: the copy waits in the retry queue, then is dead-lettered back to the main queue.
            Expiration = retry ? ((long)_options.RetryDelay.TotalMilliseconds).ToString() : null,
        };

        // The default exchange ("") routes straight to the queue with that name.
        await channel.BasicPublishAsync("", queue, mandatory: true, properties, delivery.Body);
    }

    private static int ReadRetryCount(IDictionary<string, object?>? headers) =>
        headers?.TryGetValue(RetryCountHeader, out var value) == true ? value switch
        {
            int i => i,
            long l => (int)l,
            byte[] bytes when int.TryParse(Encoding.UTF8.GetString(bytes), out var parsed) => parsed,
            _ => 0,
        } : 0;

    private static Guid ParseGuid(string? value) => Guid.TryParse(value, out var id) ? id : Guid.Empty;

    private static string Truncate(string value) =>
        value.Length > MaxHeaderErrorLength ? value[..MaxHeaderErrorLength] : value;

    private async Task DisposeChannelAsync()
    {
        if (_channel is null) return;
        try { await _channel.DisposeAsync(); } catch { /* already broken */ }
        _channel = null;
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        await base.StopAsync(cancellationToken);
        await DisposeChannelAsync();
    }
}
