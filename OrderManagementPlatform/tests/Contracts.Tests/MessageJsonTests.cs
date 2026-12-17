using System.Text;
using System.Text.Json;
using Contracts.Inventory;
using Contracts.Messaging;
using Contracts.Orders;
using Contracts.Payment;

namespace Contracts.Tests;

public class MessageJsonTests
{
    private static readonly Guid OrderId = Guid.Parse("7b8e9f10-1112-4314-9516-a7b8c9d0e1f2");
    private static readonly Guid ProductId = Guid.Parse("3f0c2a6e-6c1a-4d5e-9a5b-1f2e3d4c5b6a");

    [Fact]
    public void Serializes_with_camel_case_names()
    {
        var json = Encoding.UTF8.GetString(MessageJson.Serialize(
            new ReserveInventory(OrderId, [new OrderLine(ProductId, 3)])));

        Assert.Equal(
            $$"""{"orderId":"{{OrderId}}","lines":[{"productId":"{{ProductId}}","quantity":3}]}""",
            json);
    }

    [Fact]
    public void Static_name_is_not_part_of_the_body()
    {
        var json = Encoding.UTF8.GetString(MessageJson.Serialize(new CommitInventory(OrderId)));
        Assert.DoesNotContain("inventory.commit", json);
    }

    [Fact]
    public void Reading_ignores_unknown_fields_so_publishers_can_add_fields_first()
    {
        var body = Encoding.UTF8.GetBytes(
            $$"""{"orderId":"{{OrderId}}","reason":"Payment failed","addedLater":42}""");

        var message = MessageJson.Deserialize<ReleaseInventory>(body);

        Assert.Equal(new ReleaseInventory(OrderId, "Payment failed"), message);
    }

    [Fact]
    public void Null_body_is_rejected() =>
        Assert.Throws<JsonException>(() => MessageJson.Deserialize<CommitInventory>("null"u8));

    [Fact]
    public void Every_message_survives_a_round_trip()
    {
        var now = new DateTimeOffset(2026, 12, 17, 10, 0, 0, TimeSpan.Zero);
        AssertRoundTrip(new ReserveInventory(OrderId, [new OrderLine(ProductId, 2)]));
        AssertRoundTrip(new CommitInventory(OrderId));
        AssertRoundTrip(new ReleaseInventory(OrderId, "Payment failed"));
        AssertRoundTrip(new InventoryReserved(OrderId, now));
        AssertRoundTrip(new InventoryReservationFailed(OrderId, [new StockShortfall(ProductId, 5, 2)]));
        AssertRoundTrip(new InventoryReservationExpired(OrderId));
        AssertRoundTrip(new ProcessPayment(OrderId, 89.90m, "USD"));
        AssertRoundTrip(new PaymentCompleted(OrderId, Guid.NewGuid()));
        AssertRoundTrip(new PaymentFailed(OrderId, "Card declined"));
        AssertRoundTrip(new OrderConfirmed(OrderId));
        AssertRoundTrip(new OrderCancelled(OrderId, "Insufficient stock"));
        AssertRoundTrip(new OrderConfirmed(OrderId, Guid.NewGuid(), "alice@example.com", 179.80m, "USD"));
        AssertRoundTrip(new OrderCancelled(OrderId, "Payment failed", Guid.NewGuid(), "alice@example.com", 1200m, "USD"));
    }

    [Fact]
    public void Order_events_published_before_the_customer_fields_still_read()
    {
        // Contract rule: evolve by adding optional fields only. An old body must still deserialize.
        var confirmed = MessageJson.Deserialize<OrderConfirmed>(Encoding.UTF8.GetBytes($$"""{"orderId":"{{OrderId}}"}"""));
        var cancelled = MessageJson.Deserialize<OrderCancelled>(Encoding.UTF8.GetBytes($$"""{"orderId":"{{OrderId}}","reason":"No stock"}"""));

        Assert.Equal(OrderId, confirmed.OrderId);
        Assert.Null(confirmed.CustomerId);
        Assert.Null(confirmed.CustomerEmail);
        Assert.Null(confirmed.Total);
        Assert.Equal("No stock", cancelled.Reason);
        Assert.Null(cancelled.CustomerEmail);
    }

    // Records holding lists compare lists by reference, so compare the serialized form instead.
    private static void AssertRoundTrip<T>(T message) where T : IMessage
    {
        var body = MessageJson.Serialize(message);
        var copy = MessageJson.Deserialize<T>(body);
        Assert.Equal(Encoding.UTF8.GetString(body), Encoding.UTF8.GetString(MessageJson.Serialize(copy)));
    }
}
