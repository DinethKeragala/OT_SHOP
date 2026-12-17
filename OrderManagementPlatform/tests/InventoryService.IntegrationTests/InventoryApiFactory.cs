using InventoryService.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RabbitMQ.Client;
using TestSupport;
using Testcontainers.PostgreSql;
using Testcontainers.RabbitMq;

namespace InventoryService.IntegrationTests;

/// <summary>Runs InventoryService in memory against throwaway PostgreSQL and RabbitMQ containers (see ADR-0003, ADR-0006).</summary>
public sealed class InventoryApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    /// <summary>Plays IdentityService: signs access tokens the service under test accepts.</summary>
    public TestTokens Tokens { get; } = new();

    private readonly PostgreSqlContainer _db = new PostgreSqlBuilder("postgres:17")
        .Build();
    private readonly RabbitMqContainer _broker = new RabbitMqBuilder("rabbitmq:4-management").Build();

    /// <summary>A connection for the tests to send commands and watch events.</summary>
    public IConnection Broker { get; private set; } = null!;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        Tokens.Configure(builder);
        builder.UseSetting("ConnectionStrings:InventoryDb", _db.GetConnectionString());
        builder.UseSetting("ConnectionStrings:RabbitMq", _broker.GetConnectionString());
        // Fast timings so asynchronous behaviour is observable within a test.
        builder.UseSetting("RabbitMq:RetryDelay", "00:00:00.200");
        builder.UseSetting("RabbitMq:MaxDeliveryAttempts", "2");
        builder.UseSetting("RabbitMq:OutboxPollInterval", "00:00:00.100");
        builder.UseSetting("Reservations:ExpiryCheckInterval", "00:00:00.200");
    }

    public async Task InitializeAsync()
    {
        await Task.WhenAll(_db.StartAsync(), _broker.StartAsync());
        using (var scope = Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<InventoryDbContext>().Database.MigrateAsync();
        Broker = await new ConnectionFactory { Uri = new Uri(_broker.GetConnectionString()) }.CreateConnectionAsync();
    }

    /// <summary>Gives each test its own DbContext for arranging or checking data directly.</summary>
    public InventoryDbContext CreateDbContext() =>
        new(new DbContextOptionsBuilder<InventoryDbContext>().UseNpgsql(_db.GetConnectionString()).Options);

    async Task IAsyncLifetime.DisposeAsync()
    {
        await Broker.DisposeAsync();
        await base.DisposeAsync();
        Tokens.Dispose();
        await Task.WhenAll(_db.DisposeAsync().AsTask(), _broker.DisposeAsync().AsTask());
    }
}

[CollectionDefinition(Name)]
public sealed class InventoryApiCollection : ICollectionFixture<InventoryApiFactory>
{
    public const string Name = "InventoryApi";
}
