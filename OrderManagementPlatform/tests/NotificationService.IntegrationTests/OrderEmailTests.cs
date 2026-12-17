using System.Net;
using System.Net.Http.Json;
using Contracts.Messaging;
using Contracts.Orders;
using Messaging;
using Microsoft.EntityFrameworkCore;
using NotificationService.Application;
using NotificationService.Domain;
using RabbitMQ.Client;
using TestSupport;

namespace NotificationService.IntegrationTests;

/// <summary>NotificationService end to end over RabbitMQ: the test plays OrderService and publishes its events.</summary>
[Collection(NotificationApiCollection.Name)]
public sealed class OrderEmailTests(NotificationApiFactory factory) : IAsyncLifetime
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(15);
    private IChannel _channel = null!;

    public async Task InitializeAsync()
    {
        _ = factory.Server; // start the service so it declares and consumes its queue
        _channel = await factory.Broker.CreateChannelAsync();
        await Topology.DeclareExchangesAsync(_channel, CancellationToken.None);
        await WaitUntilAsync(async () => await _channel.ConsumerCountAsync(QueueNames.Main("notification")) > 0,
            "NotificationService consuming its queue");
    }

    public async Task DisposeAsync() => await _channel.DisposeAsync();

    private async Task PublishAsync<T>(T e, Guid? messageId = null) where T : IEvent
    {
        var properties = new BasicProperties
        {
            MessageId = (messageId ?? Guid.NewGuid()).ToString(), CorrelationId = e.OrderId.ToString(), Type = T.Name,
            ContentType = MessageJson.ContentType, DeliveryMode = DeliveryModes.Persistent,
        };
        await _channel.BasicPublishAsync(Exchanges.Events, T.Name, mandatory: false, properties, MessageJson.Serialize(e));
    }

    private static string NewEmail() => $"customer-{Guid.NewGuid():N}@example.com";

    private async Task<Notification> StoredAsync(Guid orderId, Func<Notification, bool> until)
    {
        Notification? found = null;
        await WaitUntilAsync(async () =>
        {
            await using var db = factory.CreateDbContext();
            found = await db.Notifications.AsNoTracking().FirstOrDefaultAsync(n => n.OrderId == orderId);
            return found is not null && until(found);
        }, $"notification for order {orderId}");
        return found!;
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
    public async Task Order_confirmed_sends_one_email_to_the_customer()
    {
        var orderId = Guid.NewGuid();
        var email = NewEmail();

        await PublishAsync(new OrderConfirmed(orderId, Guid.NewGuid(), email, 91m, "USD"));

        var stored = await StoredAsync(orderId, n => n.Status == NotificationStatus.Sent);
        Assert.Equal(NotificationType.OrderConfirmed, stored.Type);
        Assert.Equal(email, stored.Recipient);
        Assert.Equal(1, stored.Attempts);
        var sent = Assert.Single(factory.Sender.To(email));
        Assert.Contains("is confirmed", sent.Subject);
        Assert.Contains("91.00 USD", sent.TextBody);
    }

    [Fact]
    public async Task Order_cancelled_sends_the_reason()
    {
        var orderId = Guid.NewGuid();
        var email = NewEmail();

        await PublishAsync(new OrderCancelled(orderId, "Payment failed: Card declined", Guid.NewGuid(), email, 1200m, "USD"));

        await StoredAsync(orderId, n => n.Status == NotificationStatus.Sent);
        var sent = Assert.Single(factory.Sender.To(email));
        Assert.Contains("was cancelled", sent.Subject);
        Assert.Contains("Payment failed: Card declined", sent.TextBody);
    }

    [Fact]
    public async Task The_same_event_twice_sends_one_email()
    {
        var orderId = Guid.NewGuid();
        var email = NewEmail();
        var e = new OrderConfirmed(orderId, Guid.NewGuid(), email, 10m, "USD");
        var messageId = Guid.NewGuid();

        await PublishAsync(e, messageId);
        await StoredAsync(orderId, n => n.Status == NotificationStatus.Sent);
        await PublishAsync(e, messageId);       // broker redelivery
        await PublishAsync(e);                  // republished by the outbox with a new message id

        // Give the duplicates time to be handled, then check nothing more was sent.
        await Task.Delay(1000);
        Assert.Single(factory.Sender.To(email));
        await using var db = factory.CreateDbContext();
        Assert.Equal(1, await db.Notifications.CountAsync(n => n.OrderId == orderId));
    }

    [Fact]
    public async Task A_failed_send_is_retried_until_it_works()
    {
        var orderId = Guid.NewGuid();
        var email = NewEmail();
        factory.Sender.Failures[email] = 1;

        await PublishAsync(new OrderConfirmed(orderId, Guid.NewGuid(), email, 10m, "USD"));

        var stored = await StoredAsync(orderId, n => n.Status == NotificationStatus.Sent);
        Assert.Equal(2, stored.Attempts);
        Assert.Null(stored.LastError);
        Assert.Single(factory.Sender.To(email));
    }

    [Fact]
    public async Task When_every_attempt_fails_the_notification_is_marked_failed()
    {
        var orderId = Guid.NewGuid();
        var email = NewEmail();
        factory.Sender.Failures[email] = int.MaxValue;

        await PublishAsync(new OrderConfirmed(orderId, Guid.NewGuid(), email, 10m, "USD"));

        var stored = await StoredAsync(orderId, n => n.Status == NotificationStatus.Failed);
        Assert.Equal(NotificationApiFactory.MaxDeliveryAttempts, stored.Attempts);
        Assert.Contains("SMTP server unavailable", stored.LastError);
        Assert.Empty(factory.Sender.To(email));
    }

    [Fact]
    public async Task An_event_without_a_customer_email_goes_to_the_dead_letter_queue()
    {
        var before = await _channel.MessageCountAsync(QueueNames.DeadLetter("notification"));
        var orderId = Guid.NewGuid();

        await PublishAsync(new OrderConfirmed(orderId)); // published before the customer fields existed

        await WaitUntilAsync(async () => await _channel.MessageCountAsync(QueueNames.DeadLetter("notification")) > before,
            "the event in the dead-letter queue");
        await using var db = factory.CreateDbContext();
        Assert.False(await db.Notifications.AnyAsync(n => n.OrderId == orderId));
    }

    [Fact]
    public async Task Admins_can_see_what_was_sent_for_an_order()
    {
        var orderId = Guid.NewGuid();
        await PublishAsync(new OrderConfirmed(orderId, Guid.NewGuid(), NewEmail(), 10m, "USD"));
        await StoredAsync(orderId, n => n.Status == NotificationStatus.Sent);

        var admin = factory.CreateClient().WithToken(factory.Tokens.Admin());
        var list = await admin.GetFromJsonAsync<List<NotificationResponse>>($"/api/notifications?orderId={orderId}");

        var item = Assert.Single(list!);
        Assert.Equal("OrderConfirmed", item.Type);
        Assert.Equal("Sent", item.Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.GetAsync("/api/notifications")).StatusCode);
    }

    [Fact]
    public async Task Only_admins_can_use_the_api()
    {
        var url = $"/api/notifications?orderId={Guid.NewGuid()}";
        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.CreateClient().GetAsync(url)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await factory.CreateClient().WithToken(factory.Tokens.Customer()).GetAsync(url)).StatusCode);
        Assert.NotEqual(HttpStatusCode.Unauthorized, (await factory.CreateClient().GetAsync("/health")).StatusCode);
    }
}
