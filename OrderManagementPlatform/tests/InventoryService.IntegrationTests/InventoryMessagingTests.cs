using System.Net.Http.Json;
using System.Threading.Channels;
using Contracts.Inventory;
using Contracts.Messaging;
using InventoryService.Application;
using Messaging;
using Microsoft.EntityFrameworkCore;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using TestSupport;

namespace InventoryService.IntegrationTests;

/// <summary>
/// InventoryService as a saga participant: commands in over RabbitMQ, replies out through the outbox.
/// The test plays the part of OrderService.
/// </summary>
[Collection(InventoryApiCollection.Name)]
public sealed class InventoryMessagingTests(InventoryApiFactory factory) : IAsyncLifetime
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(15);

    private readonly HttpClient _client = factory.CreateClient().WithToken(factory.Tokens.Admin());
    private IChannel _channel = null!;
    private readonly Channel<BasicDeliverEventArgs> _events = Channel.CreateUnbounded<BasicDeliverEventArgs>();

    public async Task InitializeAsync()
    {
        _channel = await factory.Broker.CreateChannelAsync();
        await Topology.DeclareExchangesAsync(_channel, CancellationToken.None);

        // Listen to every inventory event, like OrderService will.
        var queue = await _channel.QueueDeclareAsync("", durable: false, exclusive: true, autoDelete: true);
        await _channel.QueueBindAsync(queue.QueueName, Exchanges.Events, "inventory.#");
        var consumer = new AsyncEventingBasicConsumer(_channel);
        consumer.ReceivedAsync += (_, e) =>
        {
            // Copy the body: the buffer is reused after this handler returns.
            _events.Writer.TryWrite(new BasicDeliverEventArgs(e.ConsumerTag, e.DeliveryTag, e.Redelivered, e.Exchange,
                e.RoutingKey, e.BasicProperties, e.Body.ToArray()));
            return Task.CompletedTask;
        };
        await _channel.BasicConsumeAsync(queue.QueueName, autoAck: true, consumer);

        await WaitUntilAsync(async () => await _channel.ConsumerCountAsync(QueueNames.Main("inventory")) > 0,
            "InventoryService consuming its queue");
    }

    public async Task DisposeAsync() => await _channel.DisposeAsync();

    private async Task<Guid> StockAsync(int quantity)
    {
        var productId = Guid.NewGuid();
        (await _client.PostAsJsonAsync("/api/inventory/items", new CreateStockItemRequest(productId, quantity)))
            .EnsureSuccessStatusCode();
        return productId;
    }

    private Task<StockItemResponse?> GetStockAsync(Guid productId) =>
        _client.GetFromJsonAsync<StockItemResponse>($"/api/inventory/items/{productId}");

    private async Task SendAsync<T>(T command) where T : ICommand
    {
        var properties = new BasicProperties
        {
            MessageId = Guid.NewGuid().ToString(), CorrelationId = command.OrderId.ToString(), Type = T.Name,
            ContentType = MessageJson.ContentType, DeliveryMode = DeliveryModes.Persistent,
        };
        await _channel.BasicPublishAsync(Exchanges.Commands, T.Name, mandatory: false, properties, MessageJson.Serialize(command));
    }

    /// <summary>Waits for the next inventory event about this order.</summary>
    private async Task<BasicDeliverEventArgs> NextEventAsync(Guid orderId)
    {
        using var cts = new CancellationTokenSource(Timeout);
        while (true)
        {
            var e = await _events.Reader.ReadAsync(cts.Token);
            if (e.BasicProperties.CorrelationId == orderId.ToString()) return e;
        }
    }

    private static async Task WaitUntilAsync(Func<Task<bool>> condition, string what)
    {
        var deadline = DateTime.UtcNow + Timeout;
        while (DateTime.UtcNow < deadline)
        {
            try { if (await condition()) return; }
            catch (RabbitMQ.Client.Exceptions.OperationInterruptedException) { /* queue not declared yet */ }
            await Task.Delay(100);
        }
        throw new TimeoutException($"Timed out: {what}.");
    }

    [Fact]
    public async Task Reserve_command_holds_stock_and_replies_reserved()
    {
        var productId = await StockAsync(10);
        var orderId = Guid.NewGuid();

        await SendAsync(new ReserveInventory(orderId, [new OrderLine(productId, 4)]));

        var reply = await NextEventAsync(orderId);
        Assert.Equal(InventoryReserved.Name, reply.BasicProperties.Type);
        var reserved = MessageJson.Deserialize<InventoryReserved>(reply.Body.Span);
        Assert.True(reserved.ExpiresAt > DateTimeOffset.UtcNow);
        Assert.Equal(4, (await GetStockAsync(productId))!.Reserved);
    }

    [Fact]
    public async Task Reserve_command_without_enough_stock_replies_failed_with_shortfalls()
    {
        var productId = await StockAsync(1);
        var orderId = Guid.NewGuid();

        await SendAsync(new ReserveInventory(orderId, [new OrderLine(productId, 3)]));

        var reply = await NextEventAsync(orderId);
        Assert.Equal(InventoryReservationFailed.Name, reply.BasicProperties.Type);
        var failed = MessageJson.Deserialize<InventoryReservationFailed>(reply.Body.Span);
        Assert.Equal([new StockShortfall(productId, 3, 1)], failed.Shortfalls);
        Assert.Equal(0, (await GetStockAsync(productId))!.Reserved);
    }

    [Fact]
    public async Task Duplicate_reserve_command_holds_stock_once_and_replies_again()
    {
        var productId = await StockAsync(10);
        var orderId = Guid.NewGuid();
        var command = new ReserveInventory(orderId, [new OrderLine(productId, 4)]);

        await SendAsync(command);
        var first = await NextEventAsync(orderId);
        await SendAsync(command);
        var second = await NextEventAsync(orderId);

        Assert.Equal(InventoryReserved.Name, first.BasicProperties.Type);
        Assert.Equal(InventoryReserved.Name, second.BasicProperties.Type);
        Assert.NotEqual(first.BasicProperties.MessageId, second.BasicProperties.MessageId);
        Assert.Equal(4, (await GetStockAsync(productId))!.Reserved);
    }

    [Fact]
    public async Task Commit_command_removes_held_units()
    {
        var productId = await StockAsync(10);
        var orderId = Guid.NewGuid();
        await SendAsync(new ReserveInventory(orderId, [new OrderLine(productId, 4)]));
        await NextEventAsync(orderId);

        await SendAsync(new CommitInventory(orderId));

        await WaitUntilAsync(async () => (await GetStockAsync(productId))!.OnHand == 6, "stock committed");
        Assert.Equal(0, (await GetStockAsync(productId))!.Reserved);
    }

    [Fact]
    public async Task Release_command_returns_held_units()
    {
        var productId = await StockAsync(10);
        var orderId = Guid.NewGuid();
        await SendAsync(new ReserveInventory(orderId, [new OrderLine(productId, 4)]));
        await NextEventAsync(orderId);

        await SendAsync(new ReleaseInventory(orderId, "Payment failed"));

        await WaitUntilAsync(async () => (await GetStockAsync(productId))!.Reserved == 0, "stock released");
        Assert.Equal(10, (await GetStockAsync(productId))!.OnHand);
    }

    [Fact]
    public async Task Invalid_reserve_command_goes_to_the_dead_letter_queue()
    {
        var orderId = Guid.NewGuid();

        await SendAsync(new ReserveInventory(orderId, [new OrderLine(Guid.NewGuid(), 0)]));

        BasicGetResult? dead = null;
        await WaitUntilAsync(async () =>
        {
            while (await _channel.BasicGetAsync(QueueNames.DeadLetter("inventory"), autoAck: true) is { } m)
                if (m.BasicProperties.CorrelationId == orderId.ToString()) { dead = m; return true; }
            return false;
        }, "dead-lettered command");
        Assert.Equal(ReserveInventory.Name, dead!.BasicProperties.Type);
    }

    [Fact]
    public async Task Http_reservation_also_replies_to_the_saga()
    {
        var productId = await StockAsync(5);
        var orderId = Guid.NewGuid();

        var response = await _client.PostAsJsonAsync("/api/inventory/reservations",
            new ReserveStockRequest(orderId, [new ReservationLineRequest(productId, 2)]));
        response.EnsureSuccessStatusCode();

        Assert.Equal(InventoryReserved.Name, (await NextEventAsync(orderId)).BasicProperties.Type);
    }

    [Fact]
    public async Task Expired_reservation_is_released_and_reported()
    {
        var productId = await StockAsync(10);
        var orderId = Guid.NewGuid();
        await SendAsync(new ReserveInventory(orderId, [new OrderLine(productId, 4)]));
        await NextEventAsync(orderId);

        // Make it due now instead of waiting 15 minutes.
        await using (var db = factory.CreateDbContext())
            await db.Reservations.Where(r => r.OrderId == orderId)
                .ExecuteUpdateAsync(s => s.SetProperty(r => r.ExpiresAt, DateTime.UtcNow.AddMinutes(-1)));

        var reply = await NextEventAsync(orderId);
        Assert.Equal(InventoryReservationExpired.Name, reply.BasicProperties.Type);
        Assert.Equal(0, (await GetStockAsync(productId))!.Reserved);
        var reservation = await _client.GetFromJsonAsync<ReservationResponse>($"/api/inventory/reservations/{orderId}");
        Assert.Equal("Expired", reservation!.Status);
    }
}
