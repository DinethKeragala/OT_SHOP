using CartService.Domain;

namespace CartService.UnitTests;

public class CartTests
{
    private static readonly DateTime T0 = new(2026, 12, 17, 10, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime T1 = T0.AddMinutes(1);

    private static Cart NewCart() => Cart.Create(Guid.NewGuid(), T0);

    [Fact]
    public void A_new_cart_is_empty()
    {
        var cart = NewCart();
        Assert.True(cart.IsEmpty);
        Assert.Equal(T0, cart.UpdatedAt);
    }

    [Fact]
    public void A_cart_needs_a_customer() =>
        Assert.Throws<DomainException>(() => Cart.Create(Guid.Empty, T0));

    [Fact]
    public void Adding_the_same_product_twice_adds_to_its_line()
    {
        var cart = NewCart();
        var product = Guid.NewGuid();

        cart.Add(product, 2, T0);
        cart.Add(product, 3, T1);

        var line = Assert.Single(cart.Lines);
        Assert.Equal(5, line.Quantity);
        Assert.Equal(T1, cart.UpdatedAt);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Adding_needs_a_positive_quantity(int quantity) =>
        Assert.Throws<DomainException>(() => NewCart().Add(Guid.NewGuid(), quantity, T0));

    [Fact]
    public void Adding_past_the_per_product_limit_is_refused()
    {
        var cart = NewCart();
        var product = Guid.NewGuid();
        cart.Add(product, Cart.MaxQuantityPerLine, T0);

        Assert.Throws<DomainException>(() => cart.Add(product, 1, T1));
        Assert.Equal(Cart.MaxQuantityPerLine, cart.Lines[0].Quantity);
    }

    [Fact]
    public void Setting_a_quantity_replaces_it_and_zero_removes_the_line()
    {
        var cart = NewCart();
        var product = Guid.NewGuid();
        cart.Add(product, 2, T0);

        cart.SetQuantity(product, 7, T0);
        Assert.Equal(7, cart.Lines[0].Quantity);

        cart.SetQuantity(product, 0, T1);
        Assert.True(cart.IsEmpty);
        Assert.Equal(T1, cart.UpdatedAt);
    }

    [Fact]
    public void Setting_zero_for_a_product_not_in_the_cart_changes_nothing()
    {
        var cart = NewCart();
        cart.SetQuantity(Guid.NewGuid(), 0, T1);
        Assert.Equal(T0, cart.UpdatedAt);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(Cart.MaxQuantityPerLine + 1)]
    public void Setting_an_out_of_range_quantity_is_refused(int quantity) =>
        Assert.Throws<DomainException>(() => NewCart().SetQuantity(Guid.NewGuid(), quantity, T0));

    [Fact]
    public void A_cart_holds_at_most_the_order_limit_of_products()
    {
        var cart = NewCart();
        for (var i = 0; i < Cart.MaxLines; i++) cart.Add(Guid.NewGuid(), 1, T0);

        Assert.Throws<DomainException>(() => cart.Add(Guid.NewGuid(), 1, T0));

        // Changing a product already in the cart is still fine.
        cart.Add(cart.Lines[0].ProductId, 1, T0);
        Assert.Equal(2, cart.Lines[0].Quantity);
    }

    [Fact]
    public void Remove_reports_whether_the_product_was_there()
    {
        var cart = NewCart();
        var product = Guid.NewGuid();
        cart.Add(product, 1, T0);

        Assert.True(cart.Remove(product, T1));
        Assert.False(cart.Remove(product, T1));
        Assert.True(cart.IsEmpty);
    }

    [Fact]
    public void After_checkout_only_the_ordered_units_leave_the_cart()
    {
        var cart = NewCart();
        var ordered = Guid.NewGuid();
        var topUp = Guid.NewGuid();
        var addedLater = Guid.NewGuid();
        cart.Add(ordered, 2, T0);
        cart.Add(topUp, 1, T0);

        // While the checkout was running: one more unit of topUp and a new product.
        cart.Add(topUp, 2, T0);
        cart.Add(addedLater, 1, T0);

        cart.RemoveOrdered([(ordered, 2), (topUp, 1)], T1);

        Assert.Equal(
            new[] { (topUp, 2), (addedLater, 1) }.OrderBy(l => l.Item1),
            cart.Lines.Select(l => (l.ProductId, l.Quantity)).OrderBy(l => l.Item1));
        Assert.Equal(T1, cart.UpdatedAt);
    }

    [Fact]
    public void After_checkout_a_line_removed_meanwhile_is_ignored()
    {
        var cart = NewCart();
        cart.RemoveOrdered([(Guid.NewGuid(), 3)], T1);
        Assert.True(cart.IsEmpty);
    }
}
