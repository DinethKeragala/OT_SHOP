using System.Net;
using System.Net.Http.Json;
using ProductService.Application;
using TestSupport;

namespace ProductService.IntegrationTests;

/// <summary>Anyone reads the catalogue; only admins change it (ADR-0013).</summary>
[Collection(ProductApiCollection.Name)]
public sealed class ProductAccessTests(ProductApiFactory factory)
{
    private static CreateProductRequest NewProduct() =>
        new($"AUTH-{Guid.NewGuid():N}"[..20].ToUpperInvariant(), "Access test", null, 5m, "USD");

    private async Task<ProductResponse> CreateAsAdminAsync()
    {
        var response = await factory.CreateClient().WithToken(factory.Tokens.Admin()).PostAsJsonAsync("/api/products", NewProduct());
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<ProductResponse>())!;
    }

    [Fact]
    public async Task Reading_the_catalogue_needs_no_token()
    {
        var product = await CreateAsAdminAsync();
        var anonymous = factory.CreateClient();

        Assert.Equal(HttpStatusCode.OK, (await anonymous.GetAsync($"/api/products/{product.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await anonymous.GetAsync($"/api/products/by-sku/{product.Sku}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await anonymous.GetAsync("/api/products")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await anonymous.GetAsync("/health")).StatusCode);
    }

    [Fact]
    public async Task Changing_the_catalogue_needs_a_token()
    {
        var product = await CreateAsAdminAsync();
        var anonymous = factory.CreateClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsJsonAsync("/api/products", NewProduct())).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsync($"/api/products/{product.Id}/deactivate", null)).StatusCode);
    }

    [Fact]
    public async Task Customers_cannot_change_the_catalogue()
    {
        var product = await CreateAsAdminAsync();
        var customer = factory.CreateClient().WithToken(factory.Tokens.Customer());

        Assert.Equal(HttpStatusCode.Forbidden, (await customer.PostAsJsonAsync("/api/products", NewProduct())).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await customer.PutAsJsonAsync($"/api/products/{product.Id}", new UpdateProductRequest("Hacked", null))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await customer.PutAsJsonAsync($"/api/products/{product.Id}/price", new ChangePriceRequest(0.01m, "USD"))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await customer.PostAsync($"/api/products/{product.Id}/deactivate", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await customer.PostAsync($"/api/products/{product.Id}/activate", null)).StatusCode);
    }

    [Fact]
    public async Task Expired_and_forged_tokens_are_rejected()
    {
        var expired = factory.CreateClient().WithToken(factory.Tokens.Expired());
        var forged = factory.CreateClient().WithToken(TestTokens.Forged());

        Assert.Equal(HttpStatusCode.Unauthorized, (await expired.PostAsJsonAsync("/api/products", NewProduct())).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await forged.PostAsJsonAsync("/api/products", NewProduct())).StatusCode);
    }
}
