using System.Net;
using System.Net.Http.Json;
using InventoryService.Application;
using Microsoft.AspNetCore.Mvc;
using TestSupport;

namespace InventoryService.IntegrationTests;

[Collection(InventoryApiCollection.Name)]
public sealed class StockItemsApiTests(InventoryApiFactory factory)
{
    // Tests share one database; each uses new product ids.
    private readonly HttpClient _client = factory.CreateClient().WithToken(factory.Tokens.Admin());

    private async Task<StockItemResponse> CreateAsync(int quantity = 10)
    {
        var response = await _client.PostAsJsonAsync("/api/inventory/items", new CreateStockItemRequest(Guid.NewGuid(), quantity));
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<StockItemResponse>())!;
    }

    [Fact]
    public async Task Create_then_get()
    {
        var productId = Guid.NewGuid();

        var response = await _client.PostAsJsonAsync("/api/inventory/items", new CreateStockItemRequest(productId, 25));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var created = (await response.Content.ReadFromJsonAsync<StockItemResponse>())!;
        Assert.Equal(productId, created.ProductId);
        Assert.Equal(25, created.OnHand);
        Assert.Equal(0, created.Reserved);
        Assert.Equal(25, created.Available);
        Assert.EndsWith($"/api/inventory/items/{productId}", response.Headers.Location!.ToString(), StringComparison.OrdinalIgnoreCase);

        var fetched = await _client.GetFromJsonAsync<StockItemResponse>($"/api/inventory/items/{productId}");
        Assert.Equal(created, fetched);
    }

    [Fact]
    public async Task Create_twice_returns_409()
    {
        var item = await CreateAsync();

        var response = await _client.PostAsJsonAsync("/api/inventory/items", new CreateStockItemRequest(item.ProductId, 5));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task Create_with_invalid_values_returns_400()
    {
        var negative = await _client.PostAsJsonAsync("/api/inventory/items", new CreateStockItemRequest(Guid.NewGuid(), -1));
        var emptyId = await _client.PostAsJsonAsync("/api/inventory/items", new CreateStockItemRequest(Guid.Empty, 1));

        Assert.Equal(HttpStatusCode.BadRequest, negative.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, emptyId.StatusCode);
    }

    [Fact]
    public async Task Get_unknown_returns_404()
    {
        var response = await _client.GetAsync($"/api/inventory/items/{Guid.NewGuid()}");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Get_many_returns_known_items_only()
    {
        var a = await CreateAsync(1);
        var b = await CreateAsync(2);

        var items = await _client.GetFromJsonAsync<List<StockItemResponse>>(
            $"/api/inventory/items?productIds={a.ProductId}&productIds={b.ProductId}&productIds={Guid.NewGuid()}");

        Assert.Equal(
            new[] { a, b }.OrderBy(i => i.ProductId).Select(i => i.ProductId),
            items!.Select(i => i.ProductId));
    }

    [Fact]
    public async Task Get_many_without_ids_returns_400()
    {
        var response = await _client.GetAsync("/api/inventory/items");
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Adjust_restocks_and_corrects()
    {
        var item = await CreateAsync(10);

        var up = await _client.PostAsJsonAsync($"/api/inventory/items/{item.ProductId}/adjustments", new AdjustStockRequest(5));
        var down = await _client.PostAsJsonAsync($"/api/inventory/items/{item.ProductId}/adjustments", new AdjustStockRequest(-12));

        Assert.Equal(HttpStatusCode.OK, up.StatusCode);
        Assert.Equal(HttpStatusCode.OK, down.StatusCode);
        var current = await down.Content.ReadFromJsonAsync<StockItemResponse>();
        Assert.Equal(3, current!.OnHand);
    }

    [Fact]
    public async Task Adjust_below_reserved_returns_400()
    {
        var item = await CreateAsync(10);
        var reserve = await _client.PostAsJsonAsync("/api/inventory/reservations",
            new ReserveStockRequest(Guid.NewGuid(), [new ReservationLineRequest(item.ProductId, 8)]));
        reserve.EnsureSuccessStatusCode();

        var response = await _client.PostAsJsonAsync($"/api/inventory/items/{item.ProductId}/adjustments", new AdjustStockRequest(-3));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.Contains("reserved", problem!.Detail);
    }

    [Fact]
    public async Task Adjust_unknown_returns_404()
    {
        var response = await _client.PostAsJsonAsync($"/api/inventory/items/{Guid.NewGuid()}/adjustments", new AdjustStockRequest(1));
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Concurrent_adjustments_are_all_applied()
    {
        var item = await CreateAsync(0);

        // Every request races on the same row; lost races are retried, so no increment is lost.
        var responses = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ =>
            factory.CreateClient().WithToken(factory.Tokens.Admin()).PostAsJsonAsync($"/api/inventory/items/{item.ProductId}/adjustments", new AdjustStockRequest(2))));

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
        var current = await _client.GetFromJsonAsync<StockItemResponse>($"/api/inventory/items/{item.ProductId}");
        Assert.Equal(10, current!.OnHand);
    }

    [Fact]
    public async Task Health_endpoint_reports_healthy()
    {
        var response = await _client.GetAsync("/health");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Healthy", await response.Content.ReadAsStringAsync());
    }
}
