using ProductService.Domain;

namespace ProductService.UnitTests;

public class ProductTests
{
    private static readonly DateTime T0 = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime T1 = T0.AddHours(1);

    private static Product NewProduct() => Product.Create("sku-1", "Widget", "A widget", 9.99m, "usd", T0);

    [Fact]
    public void Create_sets_fields_and_normalizes_values()
    {
        var p = Product.Create("  ab-12 ", "  Widget ", "  ", 10m, " eur ", T0);

        Assert.NotEqual(Guid.Empty, p.Id);
        Assert.Equal("AB-12", p.Sku);
        Assert.Equal("Widget", p.Name);
        Assert.Null(p.Description);
        Assert.Equal(10m, p.Price);
        Assert.Equal("EUR", p.Currency);
        Assert.True(p.IsActive);
        Assert.Equal(T0, p.CreatedAt);
        Assert.Equal(T0, p.UpdatedAt);
    }

    [Fact]
    public void Create_defaults_currency_to_USD()
    {
        var p = Product.Create("SKU", "Name", null, 1m, null, T0);
        Assert.Equal("USD", p.Currency);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Create_rejects_missing_sku(string sku) =>
        Assert.Throws<DomainException>(() => Product.Create(sku, "Name", null, 1m, null, T0));

    [Fact]
    public void Create_rejects_too_long_sku() =>
        Assert.Throws<DomainException>(() =>
            Product.Create(new string('A', Product.SkuMaxLength + 1), "Name", null, 1m, null, T0));

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public void Create_rejects_missing_name(string name) =>
        Assert.Throws<DomainException>(() => Product.Create("SKU", name, null, 1m, null, T0));

    [Fact]
    public void Create_rejects_too_long_name() =>
        Assert.Throws<DomainException>(() =>
            Product.Create("SKU", new string('n', Product.NameMaxLength + 1), null, 1m, null, T0));

    [Fact]
    public void Create_rejects_too_long_description() =>
        Assert.Throws<DomainException>(() =>
            Product.Create("SKU", "Name", new string('d', Product.DescriptionMaxLength + 1), 1m, null, T0));

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("1.001")]
    public void Create_rejects_invalid_price(string price) =>
        Assert.Throws<DomainException>(() =>
            Product.Create("SKU", "Name", null, decimal.Parse(price, System.Globalization.CultureInfo.InvariantCulture), null, T0));

    [Theory]
    [InlineData("US")]
    [InlineData("USDX")]
    [InlineData("U1D")]
    public void Create_rejects_invalid_currency(string currency) =>
        Assert.Throws<DomainException>(() => Product.Create("SKU", "Name", null, 1m, currency, T0));

    [Fact]
    public void ChangePrice_updates_price_currency_and_timestamp()
    {
        var p = NewProduct();

        p.ChangePrice(12.50m, "gbp", T1);

        Assert.Equal(12.50m, p.Price);
        Assert.Equal("GBP", p.Currency);
        Assert.Equal(T1, p.UpdatedAt);
        Assert.Equal(T0, p.CreatedAt);
    }

    [Fact]
    public void ChangePrice_rejects_invalid_price_and_keeps_old_value()
    {
        var p = NewProduct();

        Assert.Throws<DomainException>(() => p.ChangePrice(0m, null, T1));
        Assert.Equal(9.99m, p.Price);
        Assert.Equal(T0, p.UpdatedAt);
    }

    [Fact]
    public void UpdateDetails_changes_name_and_description()
    {
        var p = NewProduct();

        p.UpdateDetails("New name", "New description", T1);

        Assert.Equal("New name", p.Name);
        Assert.Equal("New description", p.Description);
        Assert.Equal(T1, p.UpdatedAt);
    }

    [Fact]
    public void Deactivate_and_Activate_toggle_state()
    {
        var p = NewProduct();

        p.Deactivate(T1);
        Assert.False(p.IsActive);
        Assert.Equal(T1, p.UpdatedAt);

        var t2 = T1.AddHours(1);
        p.Activate(t2);
        Assert.True(p.IsActive);
        Assert.Equal(t2, p.UpdatedAt);
    }

    [Fact]
    public void Deactivate_twice_does_not_touch_timestamp()
    {
        var p = NewProduct();
        p.Deactivate(T1);

        p.Deactivate(T1.AddHours(5));

        Assert.Equal(T1, p.UpdatedAt);
    }
}
