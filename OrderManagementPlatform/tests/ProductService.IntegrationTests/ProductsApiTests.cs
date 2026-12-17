using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ProductService.Application;
using TestSupport;

namespace ProductService.IntegrationTests;

[Collection(ProductApiCollection.Name)]
public sealed class ProductsApiTests(ProductApiFactory factory)
{
    private readonly HttpClient _client = factory.CreateClient().WithToken(factory.Tokens.Admin());

    // Tests share one database, so each uses its own SKUs.
    private static string UniqueSku(string prefix = "T") => $"{prefix}-{Guid.NewGuid():N}"[..20].ToUpperInvariant();

    private async Task<ProductResponse> CreateAsync(string? sku = null, string name = "Test product", decimal price = 10m)
    {
        var response = await _client.PostAsJsonAsync("/api/products",
            new CreateProductRequest(sku ?? UniqueSku(), name, "desc", price, "USD"));
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<ProductResponse>())!;
    }

    [Fact]
    public async Task Create_then_get_by_id_and_sku()
    {
        var sku = UniqueSku("kb");
        var response = await _client.PostAsJsonAsync("/api/products",
            new CreateProductRequest(sku.ToLowerInvariant(), "Keyboard", "TKL", 89.90m, "usd"));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var created = (await response.Content.ReadFromJsonAsync<ProductResponse>())!;
        Assert.Equal(sku, created.Sku);
        Assert.Equal("USD", created.Currency);
        Assert.Equal(89.90m, created.Price);
        Assert.True(created.IsActive);
        Assert.EndsWith($"/api/products/{created.Id}", response.Headers.Location!.ToString(), StringComparison.OrdinalIgnoreCase);

        var byId = await _client.GetFromJsonAsync<ProductResponse>($"/api/products/{created.Id}");
        Assert.Equal(created, byId);

        var bySku = await _client.GetFromJsonAsync<ProductResponse>($"/api/products/by-sku/{sku.ToLowerInvariant()}");
        Assert.Equal(created.Id, bySku!.Id);
    }

    [Fact]
    public async Task Get_unknown_product_returns_404()
    {
        var response = await _client.GetAsync($"/api/products/{Guid.NewGuid()}");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Duplicate_sku_returns_409_problem_details()
    {
        var sku = UniqueSku();
        await CreateAsync(sku);

        var response = await _client.PostAsJsonAsync("/api/products",
            new CreateProductRequest($"  {sku.ToLowerInvariant()} ", "Other", null, 5m, null));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.Equal(409, problem!.Status);
        Assert.Contains(sku, problem.Detail);
    }

    [Fact]
    public async Task Invalid_request_returns_400()
    {
        var response = await _client.PostAsJsonAsync("/api/products",
            new CreateProductRequest("", "", null, 0m, "US"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>();
        Assert.Contains("Sku", problem!.Errors.Keys);
        Assert.Contains("Price", problem.Errors.Keys);
    }

    [Fact]
    public async Task Domain_rule_violation_returns_400()
    {
        // Passes DataAnnotations but breaks the domain rule (max 2 decimal places).
        var response = await _client.PostAsJsonAsync("/api/products",
            new CreateProductRequest(UniqueSku(), "Name", null, 1.005m, null));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.Contains("decimal places", problem!.Detail);
    }

    [Fact]
    public async Task List_pages_and_searches()
    {
        var tag = Guid.NewGuid().ToString("N")[..8];
        for (var i = 1; i <= 3; i++)
            await CreateAsync(name: $"Search-{tag}-{i}");

        var page1 = await _client.GetFromJsonAsync<PagedResponse<ProductResponse>>(
            $"/api/products?search={tag}&page=1&pageSize=2");
        var page2 = await _client.GetFromJsonAsync<PagedResponse<ProductResponse>>(
            $"/api/products?search={tag}&page=2&pageSize=2");

        Assert.Equal(3, page1!.TotalCount);
        Assert.Equal(["Search-" + tag + "-1", "Search-" + tag + "-2"], page1.Items.Select(p => p.Name));
        Assert.Equal(["Search-" + tag + "-3"], page2!.Items.Select(p => p.Name));
    }

    [Fact]
    public async Task Update_details_and_change_price()
    {
        var product = await CreateAsync(price: 10m);

        var update = await _client.PutAsJsonAsync($"/api/products/{product.Id}",
            new UpdateProductRequest("Renamed", null));
        Assert.Equal(HttpStatusCode.OK, update.StatusCode);

        var price = await _client.PutAsJsonAsync($"/api/products/{product.Id}/price",
            new ChangePriceRequest(12.50m, "eur"));
        Assert.Equal(HttpStatusCode.OK, price.StatusCode);

        var current = await _client.GetFromJsonAsync<ProductResponse>($"/api/products/{product.Id}");
        Assert.Equal("Renamed", current!.Name);
        Assert.Null(current.Description);
        Assert.Equal(12.50m, current.Price);
        Assert.Equal("EUR", current.Currency);
        Assert.True(current.UpdatedAt >= product.UpdatedAt);
    }

    [Fact]
    public async Task Change_price_of_unknown_product_returns_404()
    {
        var response = await _client.PutAsJsonAsync($"/api/products/{Guid.NewGuid()}/price",
            new ChangePriceRequest(1m, null));
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Deactivated_product_is_hidden_from_default_list_but_still_readable()
    {
        var tag = Guid.NewGuid().ToString("N")[..8];
        var product = await CreateAsync(name: $"Deact-{tag}");

        var deactivate = await _client.PostAsync($"/api/products/{product.Id}/deactivate", null);
        Assert.Equal(HttpStatusCode.NoContent, deactivate.StatusCode);

        var active = await _client.GetFromJsonAsync<PagedResponse<ProductResponse>>($"/api/products?search={tag}");
        var all = await _client.GetFromJsonAsync<PagedResponse<ProductResponse>>(
            $"/api/products?search={tag}&includeInactive=true");
        var byId = await _client.GetFromJsonAsync<ProductResponse>($"/api/products/{product.Id}");

        Assert.Empty(active!.Items);
        Assert.Single(all!.Items);
        Assert.False(byId!.IsActive);

        var activate = await _client.PostAsync($"/api/products/{product.Id}/activate", null);
        Assert.Equal(HttpStatusCode.NoContent, activate.StatusCode);
    }

    [Fact]
    public async Task Concurrent_update_of_same_product_is_rejected()
    {
        var product = await CreateAsync();

        await using var first = factory.CreateDbContext();
        await using var second = factory.CreateDbContext();
        var a = await first.Products.SingleAsync(p => p.Id == product.Id);
        var b = await second.Products.SingleAsync(p => p.Id == product.Id);

        a.ChangePrice(20m, null, DateTime.UtcNow);
        await first.SaveChangesAsync();

        b.ChangePrice(30m, null, DateTime.UtcNow);
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => second.SaveChangesAsync());
    }

    [Fact]
    public async Task Health_endpoint_reports_healthy()
    {
        var response = await _client.GetAsync("/health");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Healthy", await response.Content.ReadAsStringAsync());
    }
}
