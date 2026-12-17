using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using Contracts.Inventory;
using Contracts.Messaging;
using Contracts.Orders;
using Contracts.Payment;
using Messaging;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using OrderService.Application;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using TestSupport;

namespace OrderService.IntegrationTests;

/// <summary>
/// OrderService as saga orchestrator, end to end over RabbitMQ. The test plays InventoryService and PaymentService:
/// it receives their commands and sends their replies.
/// </summary>
[Collection(OrderApiCollection.Name)]
public sealed class OrderSagaTests(OrderApiFactory factory) : IAsyncLifetime
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(15);

    private readonly HttpClient _client = factory.CreateClient().WithToken(factory.Tokens.Customer());
    private IChannel _channel = null!;

    // Everything OrderService sends, kept per order so each test reads only its own messages.
    private readonly ConcurrentDictionary<Guid, ConcurrentQueue<(string Name, byte[] Body)>> _sent = new();

    public async Task InitializeAsync()
    {
        _channel = await factory.Broker.CreateChannelAsync();
        await Topology.DeclareExchangesAsync(_channel, CancellationToken.None);

        var queue = await _channel.QueueDeclareAsync("", durable: false, exclusive: true, autoDelete: true);
        await _channel.QueueBindAsync(queue.QueueName, Exchanges.Commands, "inventory.*");
        await _channel.QueueBindAsync(queue.QueueName, Exchanges.Commands, "payment.*");
        await _channel.QueueBindAsync(queue.QueueName, Exchanges.Events, "order.*");
        var consumer = new AsyncEventingBasicConsumer(_channel);
        consumer.ReceivedAsync += (_, e) =>
        {
            if (Guid.TryParse(e.BasicProperties.CorrelationId, out var orderId))
                _sent.GetOrAdd(orderId, _ => new()).Enqueue((e.BasicProperties.Type!, e.Body.ToArray()));
            return Task.CompletedTask;
        };
        await _channel.BasicConsumeAsync(queue.QueueName, autoAck: true, consumer);

        await WaitUntilAsync(async () => await _channel.ConsumerCountAsync(QueueNames.Main("order")) > 0,
            "OrderService consuming its queue");
    }

    public async Task DisposeAsync() => await _channel.DisposeAsync();

    // ---- helpers ----

    private async Task<OrderResponse> PlaceAsync(decimal price = 20m, int quantity = 2)
    {
        var product = factory.Catalog.Add(price);
        var response = await _client.PostAsJsonAsync("/api/orders",
            new PlaceOrderRequest([new PlaceOrderLineRequest(product.ProductId, quantity)]));
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<OrderResponse>())!;
    }

    private Task<OrderResponse?> GetAsync(Guid id) => _client.GetFromJsonAsync<OrderResponse>($"/api/orders/{id}");

    private async Task ReplyAsync<T>(T reply) where T : IEvent
    {
        var properties = new BasicProperties
        {
            MessageId = Guid.NewGuid().ToString(), CorrelationId = reply.OrderId.ToString(), Type = T.Name,
            ContentType = MessageJson.ContentType, DeliveryMode = DeliveryModes.Persistent,
        };
        await _channel.BasicPublishAsync(Exchanges.Events, T.Name, mandatory: false, properties, MessageJson.Serialize(reply));
    }

    /// <summary>Waits until OrderService has sent a message named <typeparamref name="T"/> for this order.</summary>
    private async Task<T> SentAsync<T>(Guid orderId) where T : IMessage
    {
        T? found = default;
        await WaitUntilAsync(() =>
        {
            var match = _sent.GetValueOrDefault(orderId)?.FirstOrDefault(m => m.Name == T.Name);
            if (match is { Body: not null }) found = MessageJson.Deserialize<T>(match.Value.Body);
            return Task.FromResult(found is not null);
        }, $"{T.Name} for order {orderId}");
        return found!;
    }

    private int CountSent(Guid orderId, string name) => _sent.GetValueOrDefault(orderId)?.Count(m => m.Name == name) ?? 0;

    private async Task<OrderResponse> WaitForStatusAsync(Guid orderId, string status)
    {
        OrderResponse? order = null;
        await WaitUntilAsync(async () => (order = await GetAsync(orderId))!.Status == status, $"order {orderId} {status}");
        return order!;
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

    // ---- placing ----

    [Fact]
    public async Task Place_order_prices_it_and_sends_reserve_command()
    {
        var keyboard = factory.Catalog.Add(89.90m);
        var mouse = factory.Catalog.Add(15.25m);

        var response = await _client.PostAsJsonAsync("/api/orders", new PlaceOrderRequest(
            [new PlaceOrderLineRequest(keyboard.ProductId, 1), new PlaceOrderLineRequest(mouse.ProductId, 2)]));

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var order = (await response.Content.ReadFromJsonAsync<OrderResponse>())!;
        Assert.Equal("AwaitingStock", order.Status);
        Assert.Equal(89.90m + 2 * 15.25m, order.Total);
        Assert.Equal("USD", order.Currency);
        Assert.EndsWith($"/api/orders/{order.Id}", response.Headers.Location!.ToString(), StringComparison.OrdinalIgnoreCase);

        var reserve = await SentAsync<ReserveInventory>(order.Id);
        Assert.Equal(
            new[] { (keyboard.ProductId, 1), (mouse.ProductId, 2) }.OrderBy(l => l.ProductId),
            reserve.Lines.Select(l => (l.ProductId, l.Quantity)).OrderBy(l => l.ProductId));
    }

    [Fact]
    public async Task Unknown_product_returns_400()
    {
        var response = await _client.PostAsJsonAsync("/api/orders",
            new PlaceOrderRequest([new PlaceOrderLineRequest(Guid.NewGuid(), 1)]));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.Contains("does not exist", problem!.Detail);
    }

    [Fact]
    public async Task Invalid_request_returns_400()
    {
        var response = await _client.PostAsJsonAsync("/api/orders", new PlaceOrderRequest([]));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Product_service_down_returns_503()
    {
        var product = factory.Catalog.Add(10m);
        factory.Catalog.Unavailable = true;
        try
        {
            var response = await _client.PostAsJsonAsync("/api/orders",
                new PlaceOrderRequest([new PlaceOrderLineRequest(product.ProductId, 1)]));
            Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        }
        finally
        {
            factory.Catalog.Unavailable = false;
        }
    }

    // ---- saga ----

    [Fact]
    public async Task Stock_reserved_then_payment_completed_confirms_the_order()
    {
        var order = await PlaceAsync(price: 20m, quantity: 2);
        await SentAsync<ReserveInventory>(order.Id);

        await ReplyAsync(new InventoryReserved(order.Id, DateTimeOffset.UtcNow.AddMinutes(15)));

        var payment = await SentAsync<ProcessPayment>(order.Id);
        Assert.Equal(40m, payment.Amount);
        Assert.Equal("USD", payment.Currency);
        await WaitForStatusAsync(order.Id, "AwaitingPayment");

        var paymentId = Guid.NewGuid();
        await ReplyAsync(new PaymentCompleted(order.Id, paymentId));

        await SentAsync<CommitInventory>(order.Id);
        var confirmedEvent = await SentAsync<OrderConfirmed>(order.Id);
        Assert.Equal(order.CustomerId, confirmedEvent.CustomerId); // for NotificationService
        Assert.Equal(order.CustomerEmail, confirmedEvent.CustomerEmail);
        Assert.Equal(40m, confirmedEvent.Total);
        Assert.Equal("USD", confirmedEvent.Currency);
        var confirmed = await WaitForStatusAsync(order.Id, "Confirmed");
        Assert.Equal(paymentId, confirmed.PaymentId);
        Assert.Equal(0, CountSent(order.Id, ReleaseInventory.Name));
    }

    [Fact]
    public async Task Payment_failed_releases_stock_and_cancels()
    {
        var order = await PlaceAsync();
        await ReplyAsync(new InventoryReserved(order.Id, DateTimeOffset.UtcNow.AddMinutes(15)));
        await SentAsync<ProcessPayment>(order.Id);

        await ReplyAsync(new PaymentFailed(order.Id, "Card declined"));

        var release = await SentAsync<ReleaseInventory>(order.Id);
        Assert.Contains("Card declined", release.Reason);
        var cancelled = await SentAsync<OrderCancelled>(order.Id);
        Assert.Contains("Card declined", cancelled.Reason);
        Assert.Equal(order.CustomerId, cancelled.CustomerId);
        Assert.Equal(order.CustomerEmail, cancelled.CustomerEmail);
        Assert.Equal(order.Total, cancelled.Total);
        Assert.Equal("Payment failed: Card declined", (await WaitForStatusAsync(order.Id, "Cancelled")).CancellationReason);
        Assert.Equal(0, CountSent(order.Id, CommitInventory.Name));
    }

    [Fact]
    public async Task No_stock_cancels_without_payment_or_release()
    {
        var order = await PlaceAsync();

        await ReplyAsync(new InventoryReservationFailed(order.Id, [new StockShortfall(Guid.NewGuid(), 2, 0)]));

        await SentAsync<OrderCancelled>(order.Id);
        Assert.Equal("Not enough stock.", (await WaitForStatusAsync(order.Id, "Cancelled")).CancellationReason);
        Assert.Equal(0, CountSent(order.Id, ProcessPayment.Name));
        Assert.Equal(0, CountSent(order.Id, ReleaseInventory.Name));
    }

    [Fact]
    public async Task Duplicate_reply_sends_payment_once()
    {
        var order = await PlaceAsync();
        var reply = new InventoryReserved(order.Id, DateTimeOffset.UtcNow.AddMinutes(15));

        await ReplyAsync(reply);
        await SentAsync<ProcessPayment>(order.Id);
        await ReplyAsync(reply);
        await Task.Delay(1000); // give a wrong second command time to appear

        Assert.Equal(1, CountSent(order.Id, ProcessPayment.Name));
        Assert.Equal("AwaitingPayment", (await GetAsync(order.Id))!.Status);
    }

    [Fact]
    public async Task Reservation_expired_cancels_a_waiting_order()
    {
        var order = await PlaceAsync();
        await ReplyAsync(new InventoryReserved(order.Id, DateTimeOffset.UtcNow.AddMinutes(15)));
        await SentAsync<ProcessPayment>(order.Id);

        await ReplyAsync(new InventoryReservationExpired(order.Id));

        await SentAsync<OrderCancelled>(order.Id);
        Assert.Equal("Stock reservation expired.", (await WaitForStatusAsync(order.Id, "Cancelled")).CancellationReason);
        Assert.Equal(0, CountSent(order.Id, ReleaseInventory.Name));
    }

    [Fact]
    public async Task Payment_timeout_releases_stock_and_cancels_and_late_payment_is_ignored()
    {
        var order = await PlaceAsync();
        await ReplyAsync(new InventoryReserved(order.Id, DateTimeOffset.UtcNow.AddMinutes(15)));
        await SentAsync<ProcessPayment>(order.Id);

        // Make the payment deadline pass now instead of in 10 minutes.
        await using (var db = factory.CreateDbContext())
            await db.Orders.Where(o => o.Id == order.Id)
                .ExecuteUpdateAsync(s => s.SetProperty(o => o.Deadline, DateTime.UtcNow.AddSeconds(-1)));

        await SentAsync<ReleaseInventory>(order.Id);
        await SentAsync<OrderCancelled>(order.Id);
        Assert.Equal("Timed out waiting for payment.", (await WaitForStatusAsync(order.Id, "Cancelled")).CancellationReason);

        await ReplyAsync(new PaymentCompleted(order.Id, Guid.NewGuid()));
        await Task.Delay(1000);
        Assert.Equal("Cancelled", (await GetAsync(order.Id))!.Status);
        Assert.Equal(0, CountSent(order.Id, CommitInventory.Name));
    }

    [Fact]
    public async Task Reply_for_unknown_order_is_ignored()
    {
        var orderId = Guid.NewGuid();

        await ReplyAsync(new InventoryReserved(orderId, DateTimeOffset.UtcNow));
        await Task.Delay(1000);

        Assert.Equal(0, CountSent(orderId, ProcessPayment.Name));
        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync($"/api/orders/{orderId}")).StatusCode);
    }

    // ---- reading ----

    [Fact]
    public async Task List_filters_by_status_newest_first()
    {
        var first = await PlaceAsync();
        var second = await PlaceAsync();
        await ReplyAsync(new InventoryReservationFailed(second.Id, []));
        await WaitForStatusAsync(second.Id, "Cancelled");

        var cancelled = await _client.GetFromJsonAsync<PagedResponse<OrderResponse>>("/api/orders?status=Cancelled&pageSize=100");
        var all = await _client.GetFromJsonAsync<PagedResponse<OrderResponse>>("/api/orders?pageSize=100");

        Assert.Contains(cancelled!.Items, o => o.Id == second.Id);
        Assert.DoesNotContain(cancelled.Items, o => o.Id == first.Id);
        var ids = all!.Items.Select(o => o.Id).ToList();
        Assert.True(ids.IndexOf(second.Id) < ids.IndexOf(first.Id));
    }

    [Fact]
    public async Task Health_endpoint_reports_healthy()
    {
        var response = await _client.GetAsync("/health");
        Assert.Equal("Healthy", await response.Content.ReadAsStringAsync());
    }
}
