using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using InventoryService.Application;
using InventoryService.Domain;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TestSupport;

namespace InventoryService.IntegrationTests;

[Collection(InventoryApiCollection.Name)]
public sealed class ReservationsApiTests(InventoryApiFactory factory)
{
    private readonly HttpClient _client = factory.CreateClient().WithToken(factory.Tokens.Admin());

    private async Task<Guid> StockAsync(int quantity)
    {
        var productId = Guid.NewGuid();
        var response = await _client.PostAsJsonAsync("/api/inventory/items", new CreateStockItemRequest(productId, quantity));
        response.EnsureSuccessStatusCode();
        return productId;
    }

    private Task<StockItemResponse?> GetStockAsync(Guid productId) =>
        _client.GetFromJsonAsync<StockItemResponse>($"/api/inventory/items/{productId}");

    private static ReserveStockRequest Order(Guid orderId, params (Guid ProductId, int Quantity)[] lines) =>
        new(orderId, lines.Select(l => new ReservationLineRequest(l.ProductId, l.Quantity)).ToList());

    private Task<HttpResponseMessage> ReserveAsync(ReserveStockRequest request) =>
        _client.PostAsJsonAsync("/api/inventory/reservations", request);

    [Fact]
    public async Task Reserve_holds_stock_for_every_line()
    {
        var (a, b) = (await StockAsync(10), await StockAsync(5));
        var orderId = Guid.NewGuid();

        var response = await ReserveAsync(Order(orderId, (a, 3), (b, 5)));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var reservation = (await response.Content.ReadFromJsonAsync<ReservationResponse>())!;
        Assert.Equal(orderId, reservation.OrderId);
        Assert.Equal("Pending", reservation.Status);
        Assert.Equal(2, reservation.Lines.Count);
        Assert.NotNull(reservation.ExpiresAt);
        Assert.EndsWith($"/api/inventory/reservations/{orderId}", response.Headers.Location!.ToString(), StringComparison.OrdinalIgnoreCase);

        Assert.Equal(7, (await GetStockAsync(a))!.Available);
        Assert.Equal(0, (await GetStockAsync(b))!.Available);

        var fetched = await _client.GetFromJsonAsync<ReservationResponse>($"/api/inventory/reservations/{orderId}");
        Assert.Equal(reservation.Id, fetched!.Id);
    }

    [Fact]
    public async Task Reserve_with_a_short_line_reserves_nothing_and_lists_shortfalls()
    {
        var (a, b) = (await StockAsync(10), await StockAsync(2));
        var orderId = Guid.NewGuid();

        var response = await ReserveAsync(Order(orderId, (a, 3), (b, 5)));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("Insufficient stock", problem.RootElement.GetProperty("title").GetString());
        var shortfall = Assert.Single(problem.RootElement.GetProperty("shortfalls").EnumerateArray());
        Assert.Equal(b, shortfall.GetProperty("productId").GetGuid());
        Assert.Equal(5, shortfall.GetProperty("requested").GetInt32());
        Assert.Equal(2, shortfall.GetProperty("available").GetInt32());

        Assert.Equal(10, (await GetStockAsync(a))!.Available);
        Assert.Equal(2, (await GetStockAsync(b))!.Available);

        // The rejection is stored so a redelivered request gets the same answer.
        var stored = await _client.GetFromJsonAsync<ReservationResponse>($"/api/inventory/reservations/{orderId}");
        Assert.Equal("Rejected", stored!.Status);
    }

    [Fact]
    public async Task Reserve_unknown_product_is_rejected()
    {
        var response = await ReserveAsync(Order(Guid.NewGuid(), (Guid.NewGuid(), 1)));
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task Repeated_reserve_returns_existing_reservation_without_holding_more()
    {
        var a = await StockAsync(10);
        var request = Order(Guid.NewGuid(), (a, 4));

        var first = await ReserveAsync(request);
        var second = await ReserveAsync(request);

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.Equal(
            (await first.Content.ReadFromJsonAsync<ReservationResponse>())!.Id,
            (await second.Content.ReadFromJsonAsync<ReservationResponse>())!.Id);
        Assert.Equal(4, (await GetStockAsync(a))!.Reserved);
    }

    [Fact]
    public async Task Repeated_rejected_reserve_stays_rejected_after_restock()
    {
        var a = await StockAsync(1);
        var request = Order(Guid.NewGuid(), (a, 3));
        Assert.Equal(HttpStatusCode.Conflict, (await ReserveAsync(request)).StatusCode);

        await _client.PostAsJsonAsync($"/api/inventory/items/{a}/adjustments", new AdjustStockRequest(10));
        var repeat = await ReserveAsync(request);

        Assert.Equal(HttpStatusCode.Conflict, repeat.StatusCode);
        Assert.Equal(0, (await GetStockAsync(a))!.Reserved);
    }

    [Fact]
    public async Task Same_order_with_different_lines_returns_409()
    {
        var a = await StockAsync(10);
        var orderId = Guid.NewGuid();
        await ReserveAsync(Order(orderId, (a, 1)));

        var response = await ReserveAsync(Order(orderId, (a, 2)));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.Contains("different lines", problem!.Detail);
    }

    [Fact]
    public async Task Invalid_request_returns_400()
    {
        var noLines = await ReserveAsync(new ReserveStockRequest(Guid.NewGuid(), []));
        var zeroQuantity = await ReserveAsync(Order(Guid.NewGuid(), (Guid.NewGuid(), 0)));
        var emptyOrder = await ReserveAsync(Order(Guid.Empty, (await StockAsync(1), 1)));

        Assert.Equal(HttpStatusCode.BadRequest, noLines.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, zeroQuantity.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, emptyOrder.StatusCode);
    }

    [Fact]
    public async Task Commit_removes_units_from_stock_and_is_idempotent()
    {
        var a = await StockAsync(10);
        var orderId = Guid.NewGuid();
        (await ReserveAsync(Order(orderId, (a, 4)))).EnsureSuccessStatusCode();

        var first = await _client.PostAsync($"/api/inventory/reservations/{orderId}/commit", null);
        var second = await _client.PostAsync($"/api/inventory/reservations/{orderId}/commit", null);

        Assert.Equal(HttpStatusCode.NoContent, first.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, second.StatusCode);
        var stock = (await GetStockAsync(a))!;
        Assert.Equal(6, stock.OnHand);
        Assert.Equal(0, stock.Reserved);

        var release = await _client.PostAsync($"/api/inventory/reservations/{orderId}/release", null);
        Assert.Equal(HttpStatusCode.Conflict, release.StatusCode);
    }

    [Fact]
    public async Task Release_returns_units_and_is_idempotent()
    {
        var a = await StockAsync(10);
        var orderId = Guid.NewGuid();
        (await ReserveAsync(Order(orderId, (a, 4)))).EnsureSuccessStatusCode();

        var first = await _client.PostAsync($"/api/inventory/reservations/{orderId}/release", null);
        var second = await _client.PostAsync($"/api/inventory/reservations/{orderId}/release", null);

        Assert.Equal(HttpStatusCode.NoContent, first.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, second.StatusCode);
        var stock = (await GetStockAsync(a))!;
        Assert.Equal(10, stock.OnHand);
        Assert.Equal(0, stock.Reserved);

        var commit = await _client.PostAsync($"/api/inventory/reservations/{orderId}/commit", null);
        Assert.Equal(HttpStatusCode.Conflict, commit.StatusCode);
    }

    [Fact]
    public async Task Unknown_reservation_returns_404()
    {
        var orderId = Guid.NewGuid();
        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync($"/api/inventory/reservations/{orderId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.PostAsync($"/api/inventory/reservations/{orderId}/commit", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.PostAsync($"/api/inventory/reservations/{orderId}/release", null)).StatusCode);
    }

    [Fact]
    public async Task Concurrent_orders_for_the_last_units_never_oversell()
    {
        var a = await StockAsync(3);

        // 10 orders of 1 unit race for 3 units. Each request uses its own client and DbContext.
        var responses = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ =>
            factory.CreateClient().WithToken(factory.Tokens.Admin()).PostAsJsonAsync("/api/inventory/reservations", Order(Guid.NewGuid(), (a, 1)))));

        Assert.Equal(3, responses.Count(r => r.StatusCode == HttpStatusCode.Created));
        Assert.Equal(7, responses.Count(r => r.StatusCode == HttpStatusCode.Conflict));

        var stock = (await GetStockAsync(a))!;
        Assert.Equal(3, stock.OnHand);
        Assert.Equal(3, stock.Reserved);
        Assert.Equal(0, stock.Available);
    }

    [Fact]
    public async Task Concurrent_duplicates_of_one_order_reserve_once()
    {
        var a = await StockAsync(10);
        var request = Order(Guid.NewGuid(), (a, 2));

        var responses = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ =>
            factory.CreateClient().WithToken(factory.Tokens.Admin()).PostAsJsonAsync("/api/inventory/reservations", request)));

        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Created);
        Assert.Equal(4, responses.Count(r => r.StatusCode == HttpStatusCode.OK));
        Assert.Equal(2, (await GetStockAsync(a))!.Reserved);
    }

    [Fact]
    public async Task Database_rejects_reserved_above_on_hand()
    {
        var a = await StockAsync(1);

        // Bypasses the domain rules to check the CHECK constraint, the last guard against overselling.
        await using var db = factory.CreateDbContext();
        var update = () => db.StockItems.Where(s => s.ProductId == a)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.Reserved, 2));

        await Assert.ThrowsAnyAsync<Exception>(update);
        Assert.Equal(0, (await db.StockItems.SingleAsync(s => s.ProductId == a)).Reserved);
    }
}
