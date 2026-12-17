using System.Net;
using System.Net.Http.Json;
using CartService.Application;

namespace CartService.IntegrationTests;

[Collection(CartApiCollection.Name)]
public sealed class CartApiTests(CartApiFactory factory)
{
    private static async Task<CartResponse> ReadCartAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<CartResponse>())!;
    }

    [Fact]
    public async Task A_new_customer_has_an_empty_cart()
    {
        var (client, _) = factory.CreateCustomerClient();

        var cart = await client.GetFromJsonAsync<CartResponse>("/api/cart");

        Assert.Empty(cart!.Lines);
        Assert.Equal(0, cart.ItemCount);
        Assert.Equal(0m, cart.Total);
    }

    [Fact]
    public async Task Adding_shows_current_product_details_and_merges_the_same_product()
    {
        var (client, _) = factory.CreateCustomerClient();
        var keyboard = factory.Catalog.Add(89.90m);
        var mouse = factory.Catalog.Add(15.25m);

        await ReadCartAsync(await client.PostAsJsonAsync("/api/cart/items", new AddItemRequest(keyboard.ProductId, 1)));
        await ReadCartAsync(await client.PostAsJsonAsync("/api/cart/items", new AddItemRequest(mouse.ProductId, 2)));
        var cart = await ReadCartAsync(await client.PostAsJsonAsync("/api/cart/items", new AddItemRequest(keyboard.ProductId, 1)));

        Assert.Equal(2, cart.Lines.Count);
        var line = cart.Lines.Single(l => l.ProductId == keyboard.ProductId);
        Assert.Equal(2, line.Quantity);
        Assert.Equal(keyboard.Sku, line.Sku);
        Assert.Equal(89.90m, line.UnitPrice);
        Assert.Equal(179.80m, line.LineTotal);
        Assert.True(line.Available);
        Assert.Equal(4, cart.ItemCount);
        Assert.Equal(179.80m + 30.50m, cart.Total);
        Assert.Equal("USD", cart.Currency);
        Assert.True(cart.ProductDetailsAvailable);
    }

    [Fact]
    public async Task Unknown_and_discontinued_products_cannot_be_added()
    {
        var (client, _) = factory.CreateCustomerClient();
        var discontinued = factory.Catalog.Add(5m, active: false);

        var unknown = await client.PostAsJsonAsync("/api/cart/items", new AddItemRequest(Guid.NewGuid(), 1));
        var inactive = await client.PostAsJsonAsync("/api/cart/items", new AddItemRequest(discontinued.ProductId, 1));

        Assert.Equal(HttpStatusCode.BadRequest, unknown.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, inactive.StatusCode);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1001)]
    public async Task Invalid_quantities_are_rejected(int quantity)
    {
        var (client, _) = factory.CreateCustomerClient();
        var product = factory.Catalog.Add(5m);

        var response = await client.PostAsJsonAsync("/api/cart/items", new AddItemRequest(product.ProductId, quantity));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Setting_a_quantity_replaces_it_and_zero_removes_the_product()
    {
        var (client, _) = factory.CreateCustomerClient();
        var product = factory.Catalog.Add(10m);

        var set = await ReadCartAsync(await client.PutAsJsonAsync($"/api/cart/items/{product.ProductId}", new SetQuantityRequest(3)));
        Assert.Equal(3, Assert.Single(set.Lines).Quantity);

        var removed = await ReadCartAsync(await client.PutAsJsonAsync($"/api/cart/items/{product.ProductId}", new SetQuantityRequest(0)));
        Assert.Empty(removed.Lines);
    }

    [Fact]
    public async Task Removing_a_product_and_emptying_the_cart()
    {
        var (client, customerId) = factory.CreateCustomerClient();
        var a = factory.Catalog.Add(10m);
        var b = factory.Catalog.Add(20m);
        await client.PostAsJsonAsync("/api/cart/items", new AddItemRequest(a.ProductId, 1));
        await client.PostAsJsonAsync("/api/cart/items", new AddItemRequest(b.ProductId, 1));

        var afterRemove = await ReadCartAsync(await client.DeleteAsync($"/api/cart/items/{a.ProductId}"));
        Assert.Equal(b.ProductId, Assert.Single(afterRemove.Lines).ProductId);
        Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync($"/api/cart/items/{a.ProductId}")).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync("/api/cart")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync("/api/cart")).StatusCode);
        Assert.Empty((await client.GetFromJsonAsync<CartResponse>("/api/cart"))!.Lines);
        await using var db = factory.CreateDbContext();
        Assert.False(db.Carts.Any(c => c.CustomerId == customerId));
    }

    [Fact]
    public async Task Each_customer_has_their_own_cart()
    {
        var (alice, _) = factory.CreateCustomerClient();
        var (bob, _) = factory.CreateCustomerClient();
        var product = factory.Catalog.Add(10m);

        await alice.PostAsJsonAsync("/api/cart/items", new AddItemRequest(product.ProductId, 4));

        Assert.Empty((await bob.GetFromJsonAsync<CartResponse>("/api/cart"))!.Lines);
        Assert.Equal(HttpStatusCode.NotFound, (await bob.DeleteAsync($"/api/cart/items/{product.ProductId}")).StatusCode);
        Assert.Equal(4, (await alice.GetFromJsonAsync<CartResponse>("/api/cart"))!.ItemCount);
    }

    [Fact]
    public async Task The_cart_needs_a_signed_in_user()
    {
        var anonymous = factory.CreateClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/cart")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsync("/api/cart/checkout", null)).StatusCode);
        Assert.NotEqual(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/health")).StatusCode);
    }

    [Fact]
    public async Task A_product_discontinued_after_adding_is_shown_as_unavailable()
    {
        var (client, _) = factory.CreateCustomerClient();
        var kept = factory.Catalog.Add(10m);
        var dropped = factory.Catalog.Add(99m);
        await client.PostAsJsonAsync("/api/cart/items", new AddItemRequest(kept.ProductId, 1));
        await client.PostAsJsonAsync("/api/cart/items", new AddItemRequest(dropped.ProductId, 1));

        factory.Catalog.Products[dropped.ProductId] = dropped with { IsActive = false };
        var cart = (await client.GetFromJsonAsync<CartResponse>("/api/cart"))!;

        Assert.False(cart.Lines.Single(l => l.ProductId == dropped.ProductId).Available);
        Assert.Equal(10m, cart.Total); // only what can still be bought
    }

    [Fact]
    public async Task Without_ProductService_the_cart_is_still_shown_but_nothing_can_be_added()
    {
        var (client, _) = factory.CreateCustomerClient();
        var product = factory.Catalog.Add(10m);
        await client.PostAsJsonAsync("/api/cart/items", new AddItemRequest(product.ProductId, 2));

        factory.Catalog.Unavailable = true;
        try
        {
            var cart = (await client.GetFromJsonAsync<CartResponse>("/api/cart"))!;
            Assert.False(cart.ProductDetailsAvailable);
            Assert.Null(cart.Total);
            var line = Assert.Single(cart.Lines);
            Assert.Equal(2, line.Quantity);
            Assert.Null(line.UnitPrice);

            var add = await client.PostAsJsonAsync("/api/cart/items", new AddItemRequest(product.ProductId, 1));
            Assert.Equal(HttpStatusCode.ServiceUnavailable, add.StatusCode);
        }
        finally
        {
            factory.Catalog.Unavailable = false;
        }
    }
}
