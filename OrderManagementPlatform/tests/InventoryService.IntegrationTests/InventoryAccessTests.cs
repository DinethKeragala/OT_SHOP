using System.Net;
using System.Net.Http.Json;
using InventoryService.Application;
using TestSupport;

namespace InventoryService.IntegrationTests;

/// <summary>The inventory API is for staff only (ADR-0013); the saga reaches InventoryService over RabbitMQ.</summary>
[Collection(InventoryApiCollection.Name)]
public sealed class InventoryAccessTests(InventoryApiFactory factory)
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Only_admins_can_use_the_inventory_api(bool asCustomer)
    {
        var client = factory.CreateClient();
        if (asCustomer) client.WithToken(factory.Tokens.Customer());
        var expected = asCustomer ? HttpStatusCode.Forbidden : HttpStatusCode.Unauthorized;
        var productId = Guid.NewGuid();

        Assert.Equal(expected, (await client.PostAsJsonAsync("/api/inventory/items", new CreateStockItemRequest(productId, 5))).StatusCode);
        Assert.Equal(expected, (await client.GetAsync($"/api/inventory/items/{productId}")).StatusCode);
        Assert.Equal(expected, (await client.PostAsJsonAsync($"/api/inventory/items/{productId}/adjustments", new AdjustStockRequest(1))).StatusCode);
        Assert.Equal(expected, (await client.GetAsync($"/api/inventory/reservations/{Guid.NewGuid()}")).StatusCode);
        Assert.Equal(expected, (await client.PostAsync($"/api/inventory/reservations/{Guid.NewGuid()}/commit", null)).StatusCode);
    }

    [Fact]
    public async Task Health_needs_no_token()
    {
        var response = await factory.CreateClient().GetAsync("/health");
        Assert.NotEqual(HttpStatusCode.Unauthorized, response.StatusCode);
    }
}
