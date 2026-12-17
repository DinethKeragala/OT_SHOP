using System.Collections.Concurrent;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OrderService.Application;
using OrderService.Domain;
using OrderService.Infrastructure;
using RabbitMQ.Client;
using TestSupport;
using Testcontainers.PostgreSql;
using Testcontainers.RabbitMq;

namespace OrderService.IntegrationTests;

/// <summary>Stands in for ProductService: the tests decide which products exist and whether it is reachable.</summary>
public sealed class FakeProductCatalog : IProductCatalog
{
    public ConcurrentDictionary<Guid, ProductSnapshot> Products { get; } = new();
    public bool Unavailable { get; set; }

    public ProductSnapshot Add(decimal price, string currency = "USD", bool active = true)
    {
        var product = new ProductSnapshot(Guid.NewGuid(), "SKU-" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant(),
            "Test product", price, currency, active);
        Products[product.ProductId] = product;
        return product;
    }

    public Task<IReadOnlyDictionary<Guid, ProductSnapshot>> GetProductsAsync(IReadOnlyCollection<Guid> productIds, CancellationToken ct)
    {
        if (Unavailable) throw new ProductCatalogUnavailableException("ProductService is not available. Try again later.");
        IReadOnlyDictionary<Guid, ProductSnapshot> found = productIds
            .Where(Products.ContainsKey).ToDictionary(id => id, id => Products[id]);
        return Task.FromResult(found);
    }
}

/// <summary>Runs OrderService in memory against throwaway PostgreSQL and RabbitMQ containers (ADR-0003, ADR-0006).</summary>
public sealed class OrderApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    /// <summary>Plays IdentityService: signs access tokens the service under test accepts.</summary>
    public TestTokens Tokens { get; } = new();

    private readonly PostgreSqlContainer _db = new PostgreSqlBuilder("postgres:17").Build();
    private readonly RabbitMqContainer _broker = new RabbitMqBuilder("rabbitmq:4-management").Build();

    public FakeProductCatalog Catalog { get; } = new();

    /// <summary>A connection for the tests, which play InventoryService and PaymentService.</summary>
    public IConnection Broker { get; private set; } = null!;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        Tokens.Configure(builder);
        builder.UseSetting("ConnectionStrings:OrderDb", _db.GetConnectionString());
        builder.UseSetting("ConnectionStrings:RabbitMq", _broker.GetConnectionString());
        builder.UseSetting("Services:ProductService", "http://product-service.invalid");
        builder.UseSetting("RabbitMq:RetryDelay", "00:00:00.200");
        builder.UseSetting("RabbitMq:OutboxPollInterval", "00:00:00.100");
        builder.UseSetting("Saga:TimeoutCheckInterval", "00:00:00.200");
        builder.ConfigureTestServices(services => services.AddSingleton<IProductCatalog>(Catalog));
    }

    public async Task InitializeAsync()
    {
        await Task.WhenAll(_db.StartAsync(), _broker.StartAsync());
        using (var scope = Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<OrderDbContext>().Database.MigrateAsync();
        Broker = await new ConnectionFactory { Uri = new Uri(_broker.GetConnectionString()) }.CreateConnectionAsync();
    }

    public OrderDbContext CreateDbContext() =>
        new(new DbContextOptionsBuilder<OrderDbContext>().UseNpgsql(_db.GetConnectionString()).Options);

    async Task IAsyncLifetime.DisposeAsync()
    {
        await Broker.DisposeAsync();
        await base.DisposeAsync();
        Tokens.Dispose();
        await Task.WhenAll(_db.DisposeAsync().AsTask(), _broker.DisposeAsync().AsTask());
    }
}

[CollectionDefinition(Name)]
public sealed class OrderApiCollection : ICollectionFixture<OrderApiFactory>
{
    public const string Name = "OrderApi";
}
