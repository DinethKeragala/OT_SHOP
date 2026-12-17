using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ProductService.Infrastructure;
using TestSupport;
using Testcontainers.PostgreSql;

namespace ProductService.IntegrationTests;

/// <summary>Runs ProductService in memory against a throwaway PostgreSQL container (see ADR-0003).</summary>
public sealed class ProductApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    /// <summary>Plays IdentityService: signs access tokens the service under test accepts.</summary>
    public TestTokens Tokens { get; } = new();

    private readonly PostgreSqlContainer _db = new PostgreSqlBuilder("postgres:17")
        .Build();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        Tokens.Configure(builder);
        builder.UseSetting("ConnectionStrings:ProductDb", _db.GetConnectionString());
    }

    public async Task InitializeAsync()
    {
        await _db.StartAsync();
        using var scope = Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<ProductDbContext>().Database.MigrateAsync();
    }

    /// <summary>Gives each test its own DbContext for arranging or checking data directly.</summary>
    public ProductDbContext CreateDbContext() =>
        new(new DbContextOptionsBuilder<ProductDbContext>().UseNpgsql(_db.GetConnectionString()).Options);

    async Task IAsyncLifetime.DisposeAsync()
    {
        await base.DisposeAsync();
        Tokens.Dispose();
        await _db.DisposeAsync();
    }
}

[CollectionDefinition(Name)]
public sealed class ProductApiCollection : ICollectionFixture<ProductApiFactory>
{
    public const string Name = "ProductApi";
}
