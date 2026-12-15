using InventoryService.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Testcontainers.PostgreSql;

namespace InventoryService.IntegrationTests;

/// <summary>Runs InventoryService in memory against a throwaway PostgreSQL container (see ADR-0003).</summary>
public sealed class InventoryApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly PostgreSqlContainer _db = new PostgreSqlBuilder("postgres:17")
        .Build();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:InventoryDb", _db.GetConnectionString());
    }

    public async Task InitializeAsync()
    {
        await _db.StartAsync();
        using var scope = Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<InventoryDbContext>().Database.MigrateAsync();
    }

    /// <summary>Gives each test its own DbContext for arranging or checking data directly.</summary>
    public InventoryDbContext CreateDbContext() =>
        new(new DbContextOptionsBuilder<InventoryDbContext>().UseNpgsql(_db.GetConnectionString()).Options);

    async Task IAsyncLifetime.DisposeAsync()
    {
        await base.DisposeAsync();
        await _db.DisposeAsync();
    }
}

[CollectionDefinition(Name)]
public sealed class InventoryApiCollection : ICollectionFixture<InventoryApiFactory>
{
    public const string Name = "InventoryApi";
}
