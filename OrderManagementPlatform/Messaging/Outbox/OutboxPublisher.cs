using System.Text;
using Contracts.Messaging;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;
using RabbitMQ.Client.Exceptions;

namespace Messaging.Outbox;

/// <summary>
/// Publishes unsent outbox rows to RabbitMQ and marks them sent. Delivery is at least once: a crash between
/// publishing and marking publishes the message again, which consumers must tolerate.
/// </summary>
public sealed class OutboxPublisher<TDbContext>(
    RabbitMqConnection connection,
    IServiceScopeFactory scopes,
    TimeProvider clock,
    IOptions<RabbitMqOptions> options,
    ILogger<OutboxPublisher<TDbContext>> logger) : BackgroundService
    where TDbContext : DbContext
{
    private static readonly TimeSpan CleanupInterval = TimeSpan.FromHours(1);

    private readonly RabbitMqOptions _options = options.Value;
    private IChannel? _channel;
    private DateTime _lastCleanup = DateTime.MinValue;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            var delay = _options.OutboxPollInterval;
            try
            {
                var channel = await GetChannelAsync(stoppingToken);
                var published = await PublishBatchAsync(channel, stoppingToken);
                await CleanupIfDueAsync(stoppingToken);

                // A full batch means more rows are probably waiting: go again at once.
                if (published == _options.OutboxBatchSize) continue;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex) when (ex is BrokerUnreachableException or AlreadyClosedException or OperationInterruptedException)
            {
                logger.LogWarning("Outbox publisher cannot reach RabbitMQ: {Error}. Retrying.", ex.Message);
                await ResetChannelAsync();
                delay = _options.ReconnectDelay;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Outbox publisher failed; it will try again.");
                await ResetChannelAsync();
                delay = _options.ReconnectDelay;
            }

            try { await Task.Delay(delay, clock, stoppingToken); }
            catch (OperationCanceledException) { break; }
        }
    }

    /// <summary>Publishes one batch. Returns how many rows were picked.</summary>
    private async Task<int> PublishBatchAsync(IChannel channel, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TDbContext>();
        var now = clock.GetUtcNow().UtcDateTime;

        // Row locks with SKIP LOCKED let several instances of a service share the outbox without publishing the same row.
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var batch = await db.Set<OutboxMessage>()
            .FromSqlInterpolated($"""
                SELECT * FROM outbox_messages
                WHERE sent_at IS NULL AND (next_attempt_at IS NULL OR next_attempt_at <= {now})
                ORDER BY occurred_at, id
                LIMIT {_options.OutboxBatchSize}
                FOR UPDATE SKIP LOCKED
                """)
            .ToListAsync(ct);

        foreach (var message in batch)
        {
            try
            {
                await PublishAsync(channel, message, ct);
                message.MarkSent(clock.GetUtcNow().UtcDateTime);
            }
            catch (PublishException ex)
            {
                // Nacked by the broker, or returned because no queue is bound (commands are published as mandatory).
                var reason = ex.IsReturn ? $"No queue is bound for '{message.Name}' on '{message.Exchange}'." : ex.Message;
                logger.LogWarning("Could not publish {Name} {MessageId}: {Reason}", message.Name, message.Id, reason);
                message.MarkFailed(reason, clock.GetUtcNow().UtcDateTime);
            }
        }

        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        if (batch.Count > 0)
            logger.LogDebug("Outbox published {Count} message(s).", batch.Count(m => m.SentAt is not null));
        return batch.Count;
    }

    private async Task PublishAsync(IChannel channel, OutboxMessage message, CancellationToken ct)
    {
        var properties = new BasicProperties
        {
            MessageId = message.Id.ToString(),
            CorrelationId = message.CorrelationId.ToString(),
            Type = message.Name,
            ContentType = MessageJson.ContentType,
            DeliveryMode = DeliveryModes.Persistent,
            Timestamp = new AmqpTimestamp(new DateTimeOffset(message.OccurredAt, TimeSpan.Zero).ToUnixTimeSeconds()),
            AppId = QueueNames.Main(_options.ServiceName),
        };

        // A command must reach its one handler: mandatory makes the broker return it if no queue is bound, and the row
        // stays unsent. An event with no subscriber yet is fine to drop.
        var mandatory = message.Exchange == Exchanges.Commands;

        // With publisher confirms enabled, this completes only when the broker has taken responsibility for the message.
        await channel.BasicPublishAsync(message.Exchange, message.Name, mandatory, properties,
            Encoding.UTF8.GetBytes(message.Payload), ct);
    }

    private async Task CleanupIfDueAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        if (now - _lastCleanup < CleanupInterval) return;

        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TDbContext>();
        var cutoff = now - _options.OutboxRetention;
        var deleted = await db.Set<OutboxMessage>().Where(m => m.SentAt < cutoff).ExecuteDeleteAsync(ct);
        if (deleted > 0) logger.LogInformation("Deleted {Count} sent outbox message(s).", deleted);
        _lastCleanup = now;
    }

    private async Task<IChannel> GetChannelAsync(CancellationToken ct)
    {
        if (_channel is { IsOpen: true }) return _channel;
        await ResetChannelAsync();

        var conn = await connection.GetAsync(ct);
        var channel = await conn.CreateChannelAsync(
            new CreateChannelOptions(publisherConfirmationsEnabled: true, publisherConfirmationTrackingEnabled: true), ct);
        await Topology.DeclareExchangesAsync(channel, ct);
        return _channel = channel;
    }

    private async Task ResetChannelAsync()
    {
        if (_channel is null) return;
        try { await _channel.DisposeAsync(); } catch { /* already broken */ }
        _channel = null;
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        await base.StopAsync(cancellationToken);
        await ResetChannelAsync();
    }
}
