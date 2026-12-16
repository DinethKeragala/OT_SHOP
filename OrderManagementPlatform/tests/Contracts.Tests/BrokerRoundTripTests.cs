using Contracts.Inventory;
using Contracts.Messaging;
using RabbitMQ.Client;
using Testcontainers.RabbitMq;

namespace Contracts.Tests;

/// <summary>Starts one throwaway RabbitMQ broker for the tests in this class (same image as docker-compose.yml).</summary>
public sealed class RabbitMqFixture : IAsyncLifetime
{
    private readonly RabbitMqContainer _broker = new RabbitMqBuilder("rabbitmq:4-management").Build();

    public IConnection Connection { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        await _broker.StartAsync();
        Connection = await new ConnectionFactory { Uri = new Uri(_broker.GetConnectionString()) }.CreateConnectionAsync();
    }

    public async Task DisposeAsync()
    {
        await Connection.DisposeAsync();
        await _broker.DisposeAsync();
    }
}

/// <summary>
/// Sends contracts through a real broker the way the services will: topic exchanges, routing key = message name,
/// metadata in AMQP properties, publisher confirms. Checks the conventions work end to end (docs: Messaging).
/// </summary>
public sealed class BrokerRoundTripTests(RabbitMqFixture rabbit) : IClassFixture<RabbitMqFixture>
{
    private async Task<IChannel> OpenChannelAsync()
    {
        var channel = await rabbit.Connection.CreateChannelAsync(
            new CreateChannelOptions(publisherConfirmationsEnabled: true, publisherConfirmationTrackingEnabled: true));
        await channel.ExchangeDeclareAsync(Exchanges.Commands, ExchangeType.Topic, durable: true);
        await channel.ExchangeDeclareAsync(Exchanges.Events, ExchangeType.Topic, durable: true);
        return channel;
    }

    private static async Task<string> BindQueueAsync<T>(IChannel channel) where T : IMessage
    {
        var queue = await channel.QueueDeclareAsync(queue: "", durable: false, exclusive: true, autoDelete: true);
        await channel.QueueBindAsync(queue.QueueName, Exchanges.For<T>(), T.Name);
        return queue.QueueName;
    }

    private static async Task PublishAsync<T>(IChannel channel, T message, Guid messageId, Guid correlationId) where T : IMessage
    {
        var properties = new BasicProperties
        {
            MessageId = messageId.ToString(),
            CorrelationId = correlationId.ToString(),
            Type = T.Name,
            ContentType = MessageJson.ContentType,
            DeliveryMode = DeliveryModes.Persistent,
            Timestamp = new AmqpTimestamp(DateTimeOffset.UtcNow.ToUnixTimeSeconds()),
        };
        // mandatory: the broker reports a message that no queue is bound to receive.
        await channel.BasicPublishAsync(Exchanges.For<T>(), T.Name, mandatory: true, properties, MessageJson.Serialize(message));
    }

    private static async Task<BasicGetResult> GetAsync(IChannel channel, string queue)
    {
        for (var i = 0; i < 50; i++)
        {
            if (await channel.BasicGetAsync(queue, autoAck: true) is { } result) return result;
            await Task.Delay(100);
        }
        throw new TimeoutException($"No message arrived on {queue}.");
    }

    [Fact]
    public async Task Command_reaches_the_bound_queue_with_body_and_properties()
    {
        await using var channel = await OpenChannelAsync();
        var queue = await BindQueueAsync<ReserveInventory>(channel);
        var (messageId, orderId) = (Guid.NewGuid(), Guid.NewGuid());
        var sent = new ReserveInventory(orderId, [new OrderLine(Guid.NewGuid(), 2)]);

        await PublishAsync(channel, sent, messageId, orderId);
        var received = await GetAsync(channel, queue);

        Assert.Equal(ReserveInventory.Name, received.RoutingKey);
        Assert.Equal(Exchanges.Commands, received.Exchange);
        Assert.Equal(ReserveInventory.Name, received.BasicProperties.Type);
        Assert.Equal(messageId.ToString(), received.BasicProperties.MessageId);
        Assert.Equal(orderId.ToString(), received.BasicProperties.CorrelationId);
        Assert.Equal(MessageJson.ContentType, received.BasicProperties.ContentType);
        Assert.Equal(DeliveryModes.Persistent, received.BasicProperties.DeliveryMode);

        var body = MessageJson.Deserialize<ReserveInventory>(received.Body.Span);
        Assert.Equal(orderId, body.OrderId);
        Assert.Equal(sent.Lines.Single(), body.Lines.Single());
    }

    [Fact]
    public async Task Event_is_copied_to_every_subscribed_queue()
    {
        await using var channel = await OpenChannelAsync();
        var orderServiceQueue = await BindQueueAsync<InventoryReserved>(channel);
        var auditQueue = await BindQueueAsync<InventoryReserved>(channel);
        var orderId = Guid.NewGuid();

        await PublishAsync(channel, new InventoryReserved(orderId, DateTimeOffset.UtcNow), Guid.NewGuid(), orderId);

        foreach (var queue in new[] { orderServiceQueue, auditQueue })
        {
            var received = await GetAsync(channel, queue);
            Assert.Equal(orderId, MessageJson.Deserialize<InventoryReserved>(received.Body.Span).OrderId);
        }
    }

    [Fact]
    public async Task Command_name_on_the_events_exchange_reaches_no_command_queue()
    {
        await using var channel = await OpenChannelAsync();
        var commandQueue = await BindQueueAsync<CommitInventory>(channel);

        // Same routing key, wrong exchange: commands and events never mix.
        await channel.BasicPublishAsync(Exchanges.Events, CommitInventory.Name, MessageJson.Serialize(new CommitInventory(Guid.NewGuid())));
        await Task.Delay(300);

        Assert.Null(await channel.BasicGetAsync(commandQueue, autoAck: true));
    }
}
