using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;

namespace ApiGateway.IntegrationTests;

public sealed class RoutingTests(GatewayFactory factory) : IClassFixture<GatewayFactory>
{
    private readonly HttpClient _client = factory.CreateClient();

    [Theory]
    [InlineData("/api/auth/login")]
    [InlineData("/api/users")]
    [InlineData("/api/users/me")]
    [InlineData("/api/products")]
    [InlineData("/api/products/by-sku/KB-001")]
    [InlineData("/api/inventory/items/3f0c2a6e-6c1a-4d5e-9a5b-1f2e3d4c5b6a")]
    [InlineData("/api/orders")]
    [InlineData("/api/payments/by-order/3f0c2a6e-6c1a-4d5e-9a5b-1f2e3d4c5b6a")]
    [InlineData("/api/notifications")]
    public async Task Service_routes_are_forwarded_unchanged(string path)
    {
        var echo = await _client.GetFromJsonAsync<EchoResponse>(path + "?page=2");

        Assert.Equal("GET", echo!.Method);
        Assert.Equal(path, echo.Path);
        Assert.Equal("?page=2", echo.Query);
    }

    [Fact]
    public async Task The_authorization_header_and_body_method_are_passed_on()
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/orders") { Content = JsonContent.Create(new { lines = Array.Empty<object>() }) };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "token-value");

        var response = await _client.SendAsync(request);
        var echo = await response.Content.ReadFromJsonAsync<EchoResponse>();

        Assert.Equal("POST", echo!.Method);
        Assert.Equal("Bearer token-value", echo.Authorization);
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/api/unknown")]
    [InlineData("/.well-known/jwks.json")] // IdentityService internals are not exposed
    [InlineData("/api/productsx")]
    public async Task Other_paths_are_not_forwarded(string path)
    {
        var response = await _client.GetAsync(path);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task A_service_that_is_down_gives_502()
    {
        var response = await _client.GetAsync("/api/cart");
        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
    }

    [Fact]
    public async Task Gateway_has_its_own_health_endpoint()
    {
        var response = await _client.GetAsync("/health");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Healthy", await response.Content.ReadAsStringAsync());
    }
}
