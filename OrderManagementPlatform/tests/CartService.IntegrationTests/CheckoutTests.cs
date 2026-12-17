using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using CartService.Application;

namespace CartService.IntegrationTests;

/// <summary>Checkout through the real OrderPlacementClient, with OrderService replaced at the HTTP level (ADR-0014).</summary>
[Collection(CartApiCollection.Name)]
public sealed class CheckoutTests(CartApiFactory factory)
{
    private async Task<(HttpClient Client, Guid ProductA, Guid ProductB)> CartWithTwoProductsAsync()
    {
        var (client, _) = factory.CreateCustomerClient();
        var a = factory.Catalog.Add(10m);
        var b = factory.Catalog.Add(20m);
        (await client.PostAsJsonAsync("/api/cart/items", new AddItemRequest(a.ProductId, 2))).EnsureSuccessStatusCode();
        (await client.PostAsJsonAsync("/api/cart/items", new AddItemRequest(b.ProductId, 1))).EnsureSuccessStatusCode();
        return (client, a.ProductId, b.ProductId);
    }

    private StubOrderService.Received LastRequestFrom(HttpClient client) =>
        factory.Orders.Requests.Last(r => r.Authorization == client.DefaultRequestHeaders.Authorization!.ToString());

    private static async Task<int> ItemCountAsync(HttpClient client) =>
        (await client.GetFromJsonAsync<CartResponse>("/api/cart"))!.ItemCount;

    private async Task<HttpResponseMessage> CheckoutWhileOrderServiceAnswers(HttpClient client, Func<HttpResponseMessage> respond)
    {
        factory.Orders.Respond = respond;
        try { return await client.PostAsync("/api/cart/checkout", null); }
        finally { factory.Orders.Respond = null; }
    }

    [Fact]
    public async Task Checkout_places_the_order_as_the_customer_and_empties_the_cart()
    {
        var (client, a, b) = await CartWithTwoProductsAsync();

        var response = await client.PostAsync("/api/cart/checkout", null);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var order = await response.Content.ReadFromJsonAsync<JsonElement>();
        var orderId = order.GetProperty("id").GetGuid();
        Assert.Equal("AwaitingStock", order.GetProperty("status").GetString());
        Assert.Equal($"/api/orders/{orderId}", response.Headers.Location!.OriginalString);

        // OrderService got the customer's own token and every line.
        var sent = LastRequestFrom(client);
        Assert.Equal(HttpMethod.Post, sent.Method);
        Assert.Equal("/api/orders", sent.Path);
        var lines = JsonDocument.Parse(sent.Body).RootElement.GetProperty("lines").EnumerateArray()
            .Select(l => (l.GetProperty("productId").GetGuid(), l.GetProperty("quantity").GetInt32()))
            .OrderBy(l => l.Item1);
        Assert.Equal(new[] { (a, 2), (b, 1) }.OrderBy(l => l.Item1), lines);

        Assert.Equal(0, await ItemCountAsync(client));
    }

    [Fact]
    public async Task An_empty_cart_cannot_be_checked_out()
    {
        var (client, _) = factory.CreateCustomerClient();
        var before = factory.Orders.Requests.Count;

        var response = await client.PostAsync("/api/cart/checkout", null);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(before, factory.Orders.Requests.Count);
    }

    [Fact]
    public async Task An_order_refused_by_OrderService_passes_its_problem_back_and_keeps_the_cart()
    {
        var (client, _, _) = await CartWithTwoProductsAsync();

        var response = await CheckoutWhileOrderServiceAnswers(client, () => new HttpResponseMessage(HttpStatusCode.BadRequest)
        {
            Content = new StringContent("""{"title":"Invalid order","status":400,"detail":"Product SKU-1 is no longer sold."}""",
                Encoding.UTF8, "application/problem+json"),
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType!.MediaType);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Product SKU-1 is no longer sold.", problem.GetProperty("detail").GetString());
        Assert.Equal(3, await ItemCountAsync(client));
    }

    [Fact]
    public async Task OrderService_failing_gives_503_and_keeps_the_cart()
    {
        var (client, _, _) = await CartWithTwoProductsAsync();

        var response = await CheckoutWhileOrderServiceAnswers(client, () => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal(3, await ItemCountAsync(client));
    }

    [Fact]
    public async Task OrderService_unreachable_gives_503_and_keeps_the_cart()
    {
        var (client, _, _) = await CartWithTwoProductsAsync();

        var response = await CheckoutWhileOrderServiceAnswers(client, () => throw new HttpRequestException("Connection refused"));

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal(3, await ItemCountAsync(client));
    }
}
