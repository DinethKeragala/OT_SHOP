using System.Net;
using System.Net.Http.Json;
using Authentication;
using OrderService.Application;
using TestSupport;

namespace OrderService.IntegrationTests;

/// <summary>Who can place and read orders (ADR-0013): customers only their own, admins all.</summary>
[Collection(OrderApiCollection.Name)]
public sealed class OrderAccessTests(OrderApiFactory factory)
{
    private HttpClient ClientFor(Guid userId, string email, params string[] roles) =>
        factory.CreateClient().WithToken(factory.Tokens.Create(userId, email, roles));

    private async Task<OrderResponse> PlaceAsync(HttpClient client)
    {
        var product = factory.Catalog.Add(10m);
        var response = await client.PostAsJsonAsync("/api/orders",
            new PlaceOrderRequest([new PlaceOrderLineRequest(product.ProductId, 1)]));
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<OrderResponse>())!;
    }

    [Fact]
    public async Task Without_a_valid_token_every_order_endpoint_is_401()
    {
        var anonymous = factory.CreateClient();
        var product = factory.Catalog.Add(10m);
        var body = new PlaceOrderRequest([new PlaceOrderLineRequest(product.ProductId, 1)]);

        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsJsonAsync("/api/orders", body)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/orders")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync($"/api/orders/{Guid.NewGuid()}")).StatusCode);

        var expired = factory.CreateClient().WithToken(factory.Tokens.Expired());
        Assert.Equal(HttpStatusCode.Unauthorized, (await expired.PostAsJsonAsync("/api/orders", body)).StatusCode);

        var forged = factory.CreateClient().WithToken(TestTokens.Forged());
        Assert.Equal(HttpStatusCode.Unauthorized, (await forged.GetAsync("/api/orders")).StatusCode);
    }

    [Fact]
    public async Task The_order_belongs_to_the_caller_in_the_token()
    {
        var userId = Guid.NewGuid();
        var order = await PlaceAsync(ClientFor(userId, "bob@example.com", Roles.Customer));

        Assert.Equal(userId, order.CustomerId);
        Assert.Equal("bob@example.com", order.CustomerEmail);
    }

    [Fact]
    public async Task Customers_see_only_their_own_orders()
    {
        var alice = ClientFor(Guid.NewGuid(), "alice@example.com", Roles.Customer);
        var mallory = ClientFor(Guid.NewGuid(), "mallory@example.com", Roles.Customer);
        var order = await PlaceAsync(alice);

        Assert.Equal(HttpStatusCode.OK, (await alice.GetAsync($"/api/orders/{order.Id}")).StatusCode);
        Assert.Contains(order.Id, (await alice.GetFromJsonAsync<PagedResponse<OrderResponse>>("/api/orders?pageSize=100"))!.Items.Select(o => o.Id));

        // Someone else's order looks like one that does not exist.
        Assert.Equal(HttpStatusCode.NotFound, (await mallory.GetAsync($"/api/orders/{order.Id}")).StatusCode);
        var malloryOrders = await mallory.GetFromJsonAsync<PagedResponse<OrderResponse>>("/api/orders?pageSize=100");
        Assert.DoesNotContain(order.Id, malloryOrders!.Items.Select(o => o.Id));
        Assert.Equal(0, malloryOrders.TotalCount);
    }

    [Fact]
    public async Task Admins_see_every_order()
    {
        var order = await PlaceAsync(ClientFor(Guid.NewGuid(), "carol@example.com", Roles.Customer));
        var admin = factory.CreateClient().WithToken(factory.Tokens.Admin());

        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync($"/api/orders/{order.Id}")).StatusCode);
        var all = await admin.GetFromJsonAsync<PagedResponse<OrderResponse>>("/api/orders?pageSize=100");
        Assert.Contains(order.Id, all!.Items.Select(o => o.Id));
    }

    [Fact]
    public async Task Health_needs_no_token()
    {
        var response = await factory.CreateClient().GetAsync("/health");
        Assert.NotEqual(HttpStatusCode.Unauthorized, response.StatusCode);
    }
}
