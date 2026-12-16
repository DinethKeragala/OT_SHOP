using System.Text;
using Contracts.Inventory;
using Contracts.Messaging;
using Contracts.Payment;
using Messaging.Consuming;
using Messaging.Outbox;
using Microsoft.EntityFrameworkCore;
using RabbitMQ.Client;

namespace Messaging.IntegrationTests;

[Collection(MessagingCollection.Name)]
public sealed class MessagingTests(MessagingFixture fixture)
{
    private static readonly string DeadLetterQueue = QueueNames.DeadLetter(MessagingFixture.ServiceName);

    private async Task<string> BindTestQueueAsync(IChannel channel, string exchange, string routingKey)
    {
        await Topology.DeclareExchangesAsync(channel, CancellationToken.None);
        var queue = await channel.QueueDeclareAsync("", durable: false, exclusive: true, autoDelete: true);
        await channel.QueueBindAsync(queue.QueueName, exchange, routingKey);
        return queue.QueueName;
    }

    private async Task SendCommandAsync(ReleaseInventory command)
    {
        await using var channel = await fixture.Connection.CreateChannelAsync();
        var properties = new BasicProperties
        {
            MessageId = Guid.NewGuid().ToString(), CorrelationId = command.OrderId.ToString(), Type = ReleaseInventory.Name,
        };
        await channel.BasicPublishAsync(Exchanges.Commands, ReleaseInventory.Name, false, properties, MessageJson.Serialize(command));
    }

    /// <summary>Takes dead-lettered messages until the one for this order shows up (other tests use the same DLQ).</summary>
    private async Task<BasicGetResult> GetDeadLetterAsync(Guid correlationId)
    {
        await using var channel = await fixture.Connection.CreateChannelAsync();
        BasicGetResult? found = null;
        await MessagingFixture.WaitUntilAsync(async () =>
        {
            while (await channel.BasicGetAsync(DeadLetterQueue, autoAck: false) is { } message)
            {
                if (message.BasicProperties.CorrelationId == correlationId.ToString())
                {
                    await channel.BasicAckAsync(message.DeliveryTag, false);
                    found = message;
                    return true;
                }
                await channel.BasicNackAsync(message.DeliveryTag, false, requeue: true);
                return false;
            }
            return false;
        }, $"dead letter for {correlationId}");
        return found!;
    }

    private static string Header(BasicGetResult message, string name) =>
        message.BasicProperties.Headers![name] switch
        {
            byte[] bytes => Encoding.UTF8.GetString(bytes),
            var other => other!.ToString()!,
        };

    [Fact]
    public async Task Outbox_message_is_published_with_metadata_and_marked_sent()
    {
        await using var channel = await fixture.Connection.CreateChannelAsync();
        var queue = await BindTestQueueAsync(channel, Exchanges.Events, InventoryReserved.Name);
        var orderId = Guid.NewGuid();

        await using var db = fixture.CreateDbContext();
        db.AddToOutbox(new InventoryReserved(orderId, DateTimeOffset.UtcNow), DateTime.UtcNow);
        await db.SaveChangesAsync();
        var row = await db.Set<OutboxMessage>().AsNoTracking().SingleAsync(m => m.CorrelationId == orderId);

        BasicGetResult? received = null;
        await MessagingFixture.WaitUntilAsync(async () => (received = await channel.BasicGetAsync(queue, true)) is not null,
            "published event");

        Assert.Equal(row.Id.ToString(), received!.BasicProperties.MessageId);
        Assert.Equal(orderId.ToString(), received.BasicProperties.CorrelationId);
        Assert.Equal(InventoryReserved.Name, received.BasicProperties.Type);
        Assert.Equal(DeliveryModes.Persistent, received.BasicProperties.DeliveryMode);
        Assert.Equal(orderId, MessageJson.Deserialize<InventoryReserved>(received.Body.Span).OrderId);

        await MessagingFixture.WaitUntilAsync(async () =>
        {
            await using var check = fixture.CreateDbContext();
            return (await check.Set<OutboxMessage>().SingleAsync(m => m.Id == row.Id)).SentAt is not null;
        }, "row marked sent");
    }

    [Fact]
    public async Task Command_with_no_bound_queue_stays_in_outbox_until_a_queue_exists()
    {
        var orderId = Guid.NewGuid();
        await using (var db = fixture.CreateDbContext())
        {
            db.AddToOutbox(new ProcessPayment(orderId, 10m, "USD"), DateTime.UtcNow);
            await db.SaveChangesAsync();
        }

        // No payment service: the broker returns the mandatory command and the row is kept with an error.
        await MessagingFixture.WaitUntilAsync(async () =>
        {
            await using var check = fixture.CreateDbContext();
            var row = await check.Set<OutboxMessage>().SingleAsync(m => m.CorrelationId == orderId);
            return row is { SentAt: null, Attempts: >= 1 } && row.LastError!.Contains("No queue is bound");
        }, "failed publish recorded");

        // Once the payment service's queue exists, the next try delivers it.
        await using var channel = await fixture.Connection.CreateChannelAsync();
        var queue = await BindTestQueueAsync(channel, Exchanges.Commands, ProcessPayment.Name);
        BasicGetResult? received = null;
        await MessagingFixture.WaitUntilAsync(
            async () => (received = await channel.BasicGetAsync(queue, true)) is not null, "delivered command", 30);
        Assert.Equal(orderId, MessageJson.Deserialize<ProcessPayment>(received!.Body.Span).OrderId);
    }

    [Fact]
    public async Task Handled_message_is_acknowledged_once()
    {
        var orderId = Guid.NewGuid();

        await SendCommandAsync(new ReleaseInventory(orderId, "ok"));

        await MessagingFixture.WaitUntilAsync(() => Task.FromResult(fixture.Probe.Succeeded.ContainsKey(orderId)), "handled");
        await Task.Delay(500);
        Assert.Equal([1], fixture.Probe.Attempts[orderId]);
    }

    [Fact]
    public async Task Transient_failures_are_retried_after_a_delay_until_success()
    {
        var orderId = Guid.NewGuid();

        await SendCommandAsync(new ReleaseInventory(orderId, "fail-2"));

        await MessagingFixture.WaitUntilAsync(() => Task.FromResult(fixture.Probe.Succeeded.ContainsKey(orderId)), "handled after retries");
        Assert.Equal([1, 2, 3], fixture.Probe.Attempts[orderId]);
    }

    [Fact]
    public async Task Message_failing_every_attempt_goes_to_the_dead_letter_queue()
    {
        var orderId = Guid.NewGuid();

        await SendCommandAsync(new ReleaseInventory(orderId, "always-fail"));

        var dead = await GetDeadLetterAsync(orderId);
        Assert.Equal(Enumerable.Range(1, MessagingFixture.MaxAttempts), fixture.Probe.Attempts[orderId]);
        Assert.Equal(MessagingFixture.MaxAttempts.ToString(), Header(dead, RabbitMqConsumer.RetryCountHeader));
        Assert.Contains("Still broken", Header(dead, RabbitMqConsumer.LastErrorHeader));
        Assert.Equal(ReleaseInventory.Name, Header(dead, RabbitMqConsumer.OriginalRoutingKeyHeader));
        Assert.Equal(orderId, MessageJson.Deserialize<ReleaseInventory>(dead.Body.Span).OrderId);
    }

    [Fact]
    public async Task Poison_message_goes_to_the_dead_letter_queue_without_retries()
    {
        var orderId = Guid.NewGuid();

        await SendCommandAsync(new ReleaseInventory(orderId, "poison"));

        await GetDeadLetterAsync(orderId);
        Assert.Equal([1], fixture.Probe.Attempts[orderId]);
    }

    [Fact]
    public async Task Unreadable_body_goes_to_the_dead_letter_queue()
    {
        var correlationId = Guid.NewGuid();
        await using var channel = await fixture.Connection.CreateChannelAsync();
        var properties = new BasicProperties { CorrelationId = correlationId.ToString(), Type = ReleaseInventory.Name };

        await channel.BasicPublishAsync(Exchanges.Commands, ReleaseInventory.Name, false, properties, "not json"u8.ToArray());

        var dead = await GetDeadLetterAsync(correlationId);
        Assert.Contains("not a valid 'inventory.release'", Header(dead, RabbitMqConsumer.LastErrorHeader));
    }
}
