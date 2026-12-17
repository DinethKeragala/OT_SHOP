using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using Contracts.Messaging;
using Contracts.Payment;
using Messaging;
using Microsoft.EntityFrameworkCore;
using PaymentService.Application;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using TestSupport;

namespace PaymentService.IntegrationTests;

/// <summary>The mock PaymentService as a saga participant. The test plays OrderService.</summary>
[Collection(PaymentApiCollection.Name)]
public sealed class PaymentMessagingTests(PaymentApiFactory factory) : IAsyncLifetime
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(15);

    private readonly HttpClient _client = factory.CreateClient().WithToken(factory.Tokens.Admin());
    private IChannel _channel = null!;
    private readonly ConcurrentDictionary<Guid, ConcurrentQueue<(string Name, byte[] Body)>> _replies = new();

    public async Task InitializeAsync()
    {
        _channel = await factory.Broker.CreateChannelAsync();
        await Topology.DeclareExchangesAsync(_channel, CancellationToken.None);

        var queue = await _channel.QueueDeclareAsync("", durable: false, exclusive: true, autoDelete: true);
        await _channel.QueueBindAsync(queue.QueueName, Exchanges.Events, "payment.*");
        var consumer = new AsyncEventingBasicConsumer(_channel);
        consumer.ReceivedAsync += (_, e) =>
        {
            if (Guid.TryParse(e.BasicProperties.CorrelationId, out var orderId))
                _replies.GetOrAdd(orderId, _ => new()).Enqueue((e.BasicProperties.Type!, e.Body.ToArray()));
            return Task.CompletedTask;
        };
        await _channel.BasicConsumeAsync(queue.QueueName, autoAck: true, consumer);

        await WaitUntilAsync(async () => await _channel.ConsumerCountAsync(QueueNames.Main("payment")) > 0,
            "PaymentService consuming its queue");
    }

    public async Task DisposeAsync() => await _channel.DisposeAsync();

    private async Task SendAsync(ProcessPayment command)
    {
        var properties = new BasicProperties
        {
            MessageId = Guid.NewGuid().ToString(), CorrelationId = command.OrderId.ToString(), Type = ProcessPayment.Name,
            ContentType = MessageJson.ContentType, DeliveryMode = DeliveryModes.Persistent,
        };
        await _channel.BasicPublishAsync(Exchanges.Commands, ProcessPayment.Name, mandatory: false, properties,
            MessageJson.Serialize(command));
    }

    private async Task<List<(string Name, byte[] Body)>> RepliesAsync(Guid orderId, int count)
    {
        await WaitUntilAsync(() => Task.FromResult((_replies.GetValueOrDefault(orderId)?.Count ?? 0) >= count),
            $"{count} reply/replies for {orderId}");
        return _replies[orderId].ToList();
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
    public async Task Amount_within_limit_is_paid()
    {
        var orderId = Guid.NewGuid();

        await SendAsync(new ProcessPayment(orderId, 99.90m, "USD"));

        var reply = Assert.Single(await RepliesAsync(orderId, 1));
        Assert.Equal(PaymentCompleted.Name, reply.Name);
        var completed = MessageJson.Deserialize<PaymentCompleted>(reply.Body);

        var payment = await _client.GetFromJsonAsync<PaymentResponse>($"/api/payments/by-order/{orderId}");
        Assert.Equal("Completed", payment!.Status);
        Assert.Equal(completed.PaymentId, payment.Id);
        Assert.Equal(99.90m, payment.Amount);
    }

    [Fact]
    public async Task Amount_above_limit_is_declined()
    {
        var orderId = Guid.NewGuid();

        await SendAsync(new ProcessPayment(orderId, PaymentApiFactory.DeclineAbove + 0.01m, "USD"));

        var reply = Assert.Single(await RepliesAsync(orderId, 1));
        Assert.Equal(PaymentFailed.Name, reply.Name);
        Assert.Contains("Card declined", MessageJson.Deserialize<PaymentFailed>(reply.Body).Reason);
        Assert.Equal("Failed", (await _client.GetFromJsonAsync<PaymentResponse>($"/api/payments/by-order/{orderId}"))!.Status);
    }

    [Fact]
    public async Task Invalid_command_is_answered_with_failed_so_the_order_does_not_wait()
    {
        var orderId = Guid.NewGuid();

        await SendAsync(new ProcessPayment(orderId, 0m, "USD"));

        var reply = Assert.Single(await RepliesAsync(orderId, 1));
        Assert.Equal(PaymentFailed.Name, reply.Name);
        Assert.Equal("Invalid amount.", MessageJson.Deserialize<PaymentFailed>(reply.Body).Reason);
    }

    [Fact]
    public async Task Duplicate_command_charges_once_and_replies_with_the_same_payment()
    {
        var orderId = Guid.NewGuid();
        var command = new ProcessPayment(orderId, 10m, "USD");

        await SendAsync(command);
        await RepliesAsync(orderId, 1);
        await SendAsync(command);
        var replies = await RepliesAsync(orderId, 2);

        var ids = replies.Select(r => MessageJson.Deserialize<PaymentCompleted>(r.Body).PaymentId).Distinct();
        Assert.Single(ids);
        await using var db = factory.CreateDbContext();
        Assert.Equal(1, await db.Payments.CountAsync(p => p.OrderId == orderId));
    }

    [Fact]
    public async Task Unknown_order_returns_404()
    {
        var response = await _client.GetAsync($"/api/payments/by-order/{Guid.NewGuid()}");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Health_endpoint_reports_healthy()
    {
        var response = await _client.GetAsync("/health");
        Assert.Equal("Healthy", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Payments_api_is_for_admins_only()
    {
        var url = $"/api/payments/by-order/{Guid.NewGuid()}";
        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.CreateClient().GetAsync(url)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await factory.CreateClient().WithToken(factory.Tokens.Customer()).GetAsync(url)).StatusCode);
        Assert.NotEqual(HttpStatusCode.Unauthorized, (await factory.CreateClient().GetAsync("/health")).StatusCode);
    }
}
