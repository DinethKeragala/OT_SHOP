using OrderService.Domain;

namespace OrderService.UnitTests;

public class OrderTests
{
    private static readonly DateTime T0 = new(2026, 12, 17, 10, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime T1 = T0.AddMinutes(1);
    private static readonly TimeSpan StockTimeout = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan PaymentTimeout = TimeSpan.FromMinutes(10);
    private static readonly OrderCustomer Customer = new(Guid.NewGuid(), "alice@example.com");

    private static ProductSnapshot Product(decimal price = 10m, string currency = "USD", bool active = true) =>
        new(Guid.NewGuid(), "SKU-" + Guid.NewGuid().ToString("N")[..6], "Product", price, currency, active);

    private static Dictionary<Guid, ProductSnapshot> Catalog(params ProductSnapshot[] products) =>
        products.ToDictionary(p => p.ProductId);

    private static Order NewOrder()
    {
        var p = Product(25m);
        return Order.Place(Customer, [(p.ProductId, 2)], Catalog(p), T0, StockTimeout);
    }

    private static Order AwaitingPayment()
    {
        var order = NewOrder();
        order.StockReserved(T1, PaymentTimeout);
        return order;
    }

    [Fact]
    public void Place_records_the_customer()
    {
        var p = Product();
        var order = Order.Place(new OrderCustomer(Customer.Id, "  alice@example.com "), [(p.ProductId, 1)], Catalog(p), T0, StockTimeout);

        Assert.Equal(Customer.Id, order.CustomerId);
        Assert.Equal("alice@example.com", order.CustomerEmail);
    }

    [Theory]
    [InlineData(false, "alice@example.com")]
    [InlineData(true, "")]
    [InlineData(true, "   ")]
    public void Place_needs_a_customer_id_and_email(bool hasId, string email)
    {
        var p = Product();
        var customer = new OrderCustomer(hasId ? Guid.NewGuid() : Guid.Empty, email);

        Assert.Throws<DomainException>(() => Order.Place(customer, [(p.ProductId, 1)], Catalog(p), T0, StockTimeout));
    }

    [Fact]
    public void Place_copies_prices_merges_lines_and_computes_total()
    {
        var keyboard = Product(89.90m);
        var mouse = Product(15.25m);

        var order = Order.Place(Customer, [(keyboard.ProductId, 1), (mouse.ProductId, 2), (keyboard.ProductId, 1)],
            Catalog(keyboard, mouse), T0, StockTimeout);

        Assert.Equal(OrderStatus.AwaitingStock, order.Status);
        Assert.Equal(2, order.Lines.Count);
        Assert.Equal(2, order.Lines.Single(l => l.ProductId == keyboard.ProductId).Quantity);
        Assert.Equal(keyboard.Sku, order.Lines.Single(l => l.ProductId == keyboard.ProductId).Sku);
        Assert.Equal(2 * 89.90m + 2 * 15.25m, order.Total);
        Assert.Equal("USD", order.Currency);
        Assert.Equal(T0 + StockTimeout, order.Deadline);
    }

    [Fact]
    public void Place_rejects_unknown_product() =>
        Assert.Throws<DomainException>(() => Order.Place(Customer, [(Guid.NewGuid(), 1)], Catalog(), T0, StockTimeout));

    [Fact]
    public void Place_rejects_inactive_product()
    {
        var p = Product(active: false);
        Assert.Throws<DomainException>(() => Order.Place(Customer, [(p.ProductId, 1)], Catalog(p), T0, StockTimeout));
    }

    [Fact]
    public void Place_rejects_mixed_currencies()
    {
        var (usd, eur) = (Product(currency: "USD"), Product(currency: "EUR"));
        var ex = Assert.Throws<DomainException>(() =>
            Order.Place(Customer, [(usd.ProductId, 1), (eur.ProductId, 1)], Catalog(usd, eur), T0, StockTimeout));
        Assert.Contains("same currency", ex.Message);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(Order.MaxQuantityPerLine + 1)]
    public void Place_rejects_invalid_quantity(int quantity)
    {
        var p = Product();
        Assert.Throws<DomainException>(() => Order.Place(Customer, [(p.ProductId, quantity)], Catalog(p), T0, StockTimeout));
    }

    [Fact]
    public void Place_rejects_empty_order() =>
        Assert.Throws<DomainException>(() => Order.Place(Customer, [], Catalog(), T0, StockTimeout));

    [Fact]
    public void Happy_path_reaches_confirmed()
    {
        var order = NewOrder();
        var paymentId = Guid.NewGuid();

        Assert.True(order.StockReserved(T1, PaymentTimeout));
        Assert.Equal(OrderStatus.AwaitingPayment, order.Status);
        Assert.Equal(T1 + PaymentTimeout, order.Deadline);

        Assert.True(order.PaymentSucceeded(paymentId, T1));
        Assert.Equal(OrderStatus.Confirmed, order.Status);
        Assert.Equal(paymentId, order.PaymentId);
        Assert.Null(order.Deadline);
    }

    [Fact]
    public void Duplicate_replies_change_nothing()
    {
        var order = AwaitingPayment();
        var deadline = order.Deadline;

        Assert.False(order.StockReserved(T1.AddMinutes(1), PaymentTimeout));
        Assert.Equal(deadline, order.Deadline);

        order.PaymentSucceeded(Guid.NewGuid(), T1);
        Assert.False(order.PaymentSucceeded(Guid.NewGuid(), T1));
        Assert.False(order.PaymentFailed("late", T1));
        Assert.Equal(OrderStatus.Confirmed, order.Status);
    }

    [Fact]
    public void Stock_unavailable_cancels_only_while_awaiting_stock()
    {
        var order = NewOrder();
        Assert.True(order.StockUnavailable(T1));
        Assert.Equal(OrderStatus.Cancelled, order.Status);
        Assert.Equal("Not enough stock.", order.CancellationReason);

        Assert.False(AwaitingPayment().StockUnavailable(T1));
    }

    [Fact]
    public void Payment_failure_cancels_with_reason()
    {
        var order = AwaitingPayment();

        Assert.True(order.PaymentFailed("Card declined", T1));

        Assert.Equal(OrderStatus.Cancelled, order.Status);
        Assert.Equal("Payment failed: Card declined", order.CancellationReason);
    }

    [Fact]
    public void Reservation_expiry_cancels_a_waiting_order_but_not_a_confirmed_one()
    {
        var waiting = AwaitingPayment();
        Assert.True(waiting.ReservationExpired(T1));
        Assert.Equal(OrderStatus.Cancelled, waiting.Status);

        var confirmed = AwaitingPayment();
        confirmed.PaymentSucceeded(Guid.NewGuid(), T1);
        Assert.False(confirmed.ReservationExpired(T1));
        Assert.Equal(OrderStatus.Confirmed, confirmed.Status);
    }

    [Fact]
    public void Timeout_applies_only_after_the_deadline()
    {
        var order = NewOrder();

        Assert.False(order.TimeOut(T0 + StockTimeout - TimeSpan.FromSeconds(1)));
        Assert.True(order.TimeOut(T0 + StockTimeout));
        Assert.Equal(OrderStatus.Cancelled, order.Status);
        Assert.Equal("Timed out waiting for stock.", order.CancellationReason);
    }

    [Fact]
    public void Payment_timeout_names_the_payment_step()
    {
        var order = AwaitingPayment();

        Assert.True(order.TimeOut(T1 + PaymentTimeout));
        Assert.Equal("Timed out waiting for payment.", order.CancellationReason);
    }

    [Fact]
    public void Late_payment_after_cancellation_is_ignored()
    {
        var order = AwaitingPayment();
        order.TimeOut(T1 + PaymentTimeout);

        Assert.False(order.PaymentSucceeded(Guid.NewGuid(), T1 + PaymentTimeout));
        Assert.Equal(OrderStatus.Cancelled, order.Status);
        Assert.Null(order.PaymentId);
    }
}
