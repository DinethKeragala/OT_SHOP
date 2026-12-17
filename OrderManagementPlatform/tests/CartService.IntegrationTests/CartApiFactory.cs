using System.Collections.Concurrent;
using System.Net;
using System.Text;
using CartService.Application;
using CartService.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TestSupport;
using Testcontainers.PostgreSql;

namespace CartService.IntegrationTests;

/// <summary>Stands in for ProductService: the tests decide which products exist and whether it is reachable.</summary>
public sealed class FakeProductCatalog : IProductCatalog
{
    public ConcurrentDictionary<Guid, ProductInfo> Products { get; } = new();
    public bool Unavailable { get; set; }

    public ProductInfo Add(decimal price, string currency = "USD", bool active = true)
    {
        var product = new ProductInfo(Guid.NewGuid(), "SKU-" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant(),
            "Test product", price, currency, active);
        Products[product.ProductId] = product;
        return product;
    }

    public Task<IReadOnlyDictionary<Guid, ProductInfo>> GetProductsAsync(IReadOnlyCollection<Guid> productIds, CancellationToken ct)
    {
        if (Unavailable) throw new ProductCatalogUnavailableException("ProductService is not available. Try again later.");
        IReadOnlyDictionary<Guid, ProductInfo> found = productIds.Where(Products.ContainsKey).ToDictionary(id => id, id => Products[id]);
        return Task.FromResult(found);
    }
}

/// <summary>
/// Stands in for OrderService at the HTTP level, so the real OrderPlacementClient runs: records what it received
/// and answers as the test says (202 with an order by default).
/// </summary>
public sealed class StubOrderService
{
    public sealed record Received(HttpMethod Method, string Path, string? Authorization, string Body);

    public ConcurrentQueue<Received> Requests { get; } = new();

    /// <summary>Null: answer 202 with a new order. Otherwise this decides the answer (or throws, like a network error).</summary>
    public Func<HttpResponseMessage>? Respond { get; set; }

    public HttpMessageHandler CreateHandler() => new Handler(this);

    private sealed class Handler(StubOrderService stub) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct);
            stub.Requests.Enqueue(new Received(request.Method, request.RequestUri!.AbsolutePath,
                request.Headers.Authorization?.ToString(), body));

            if (stub.Respond is { } respond) return respond();
            var id = Guid.NewGuid();
            return new HttpResponseMessage(HttpStatusCode.Accepted)
            {
                Content = new StringContent($$"""{"id":"{{id}}","status":"AwaitingStock","total":10.0}""", Encoding.UTF8, "application/json"),
            };
        }
    }
}

/// <summary>Runs CartService in memory against a throwaway PostgreSQL container (ADR-0003).</summary>
public sealed class CartApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly PostgreSqlContainer _db = new PostgreSqlBuilder("postgres:17").Build();

    /// <summary>Plays IdentityService: signs access tokens the service accepts.</summary>
    public TestTokens Tokens { get; } = new();

    public FakeProductCatalog Catalog { get; } = new();
    public StubOrderService Orders { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        Tokens.Configure(builder);
        builder.UseSetting("ConnectionStrings:CartDb", _db.GetConnectionString());
        builder.UseSetting("Services:ProductService", "http://product-service.invalid");
        builder.UseSetting("Services:OrderService", "http://order-service.invalid");
        builder.ConfigureTestServices(services =>
        {
            services.AddSingleton<IProductCatalog>(Catalog);
            // The typed client's name is the interface name; only its transport is replaced.
            services.AddHttpClient(nameof(IOrderPlacement)).ConfigurePrimaryHttpMessageHandler(Orders.CreateHandler);
        });
    }

    public async Task InitializeAsync()
    {
        await _db.StartAsync();
        using var scope = Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<CartDbContext>().Database.MigrateAsync();
    }

    /// <summary>A client for a new customer, and that customer's id.</summary>
    public (HttpClient Client, Guid CustomerId) CreateCustomerClient()
    {
        var id = Guid.NewGuid();
        return (CreateClient().WithToken(Tokens.Customer(id)), id);
    }

    public CartDbContext CreateDbContext() =>
        new(new DbContextOptionsBuilder<CartDbContext>().UseNpgsql(_db.GetConnectionString()).Options);

    async Task IAsyncLifetime.DisposeAsync()
    {
        await base.DisposeAsync();
        Tokens.Dispose();
        await _db.DisposeAsync();
    }
}

[CollectionDefinition(Name)]
public sealed class CartApiCollection : ICollectionFixture<CartApiFactory>
{
    public const string Name = "CartApi";
}
