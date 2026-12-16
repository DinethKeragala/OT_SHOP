using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PaymentService.Infrastructure;
using RabbitMQ.Client;
using Testcontainers.PostgreSql;
using Testcontainers.RabbitMq;

namespace PaymentService.IntegrationTests;

/// <summary>Runs PaymentService in memory against throwaway PostgreSQL and RabbitMQ containers (ADR-0003, ADR-0006).</summary>
public sealed class PaymentApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    public const decimal DeclineAbove = 1000m;

    private readonly PostgreSqlContainer _db = new PostgreSqlBuilder("postgres:17").Build();
    private readonly RabbitMqContainer _broker = new RabbitMqBuilder("rabbitmq:4-management").Build();

    /// <summary>A connection for the tests, which play OrderService.</summary>
    public IConnection Broker { get; private set; } = null!;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:PaymentDb", _db.GetConnectionString());
        builder.UseSetting("ConnectionStrings:RabbitMq", _broker.GetConnectionString());
        builder.UseSetting("RabbitMq:RetryDelay", "00:00:00.200");
        builder.UseSetting("RabbitMq:OutboxPollInterval", "00:00:00.100");
        builder.UseSetting("MockPaymentGateway:ProcessingDelay", "00:00:00");
        builder.UseSetting("MockPaymentGateway:DeclineAmountsAbove", DeclineAbove.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    public async Task InitializeAsync()
    {
        await Task.WhenAll(_db.StartAsync(), _broker.StartAsync());
        using (var scope = Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<PaymentDbContext>().Database.MigrateAsync();
        Broker = await new ConnectionFactory { Uri = new Uri(_broker.GetConnectionString()) }.CreateConnectionAsync();
    }

    public PaymentDbContext CreateDbContext() =>
        new(new DbContextOptionsBuilder<PaymentDbContext>().UseNpgsql(_db.GetConnectionString()).Options);

    async Task IAsyncLifetime.DisposeAsync()
    {
        await Broker.DisposeAsync();
        await base.DisposeAsync();
        await Task.WhenAll(_db.DisposeAsync().AsTask(), _broker.DisposeAsync().AsTask());
    }
}

[CollectionDefinition(Name)]
public sealed class PaymentApiCollection : ICollectionFixture<PaymentApiFactory>
{
    public const string Name = "PaymentApi";
}
