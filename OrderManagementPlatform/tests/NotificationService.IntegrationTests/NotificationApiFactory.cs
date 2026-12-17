using System.Collections.Concurrent;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NotificationService.Application;
using NotificationService.Infrastructure;
using RabbitMQ.Client;
using TestSupport;
using Testcontainers.PostgreSql;
using Testcontainers.RabbitMq;

namespace NotificationService.IntegrationTests;

/// <summary>Records emails instead of sending them; can be told to fail for a recipient.</summary>
public sealed class FakeNotificationSender : INotificationSender
{
    public ConcurrentQueue<EmailMessage> Sent { get; } = new();

    /// <summary>Recipient → how many more sends to that address fail (int.MaxValue: always).</summary>
    public ConcurrentDictionary<string, int> Failures { get; } = new();

    public Task SendAsync(EmailMessage email, CancellationToken ct)
    {
        if (Failures.TryGetValue(email.To, out var left) && left > 0)
        {
            Failures[email.To] = left == int.MaxValue ? left : left - 1;
            throw new InvalidOperationException("SMTP server unavailable (test).");
        }
        Sent.Enqueue(email);
        return Task.CompletedTask;
    }

    public List<EmailMessage> To(string recipient) => Sent.Where(e => e.To == recipient).ToList();
}

/// <summary>Runs NotificationService in memory against throwaway PostgreSQL and RabbitMQ containers (ADR-0003).</summary>
public sealed class NotificationApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    public const int MaxDeliveryAttempts = 3;

    private readonly PostgreSqlContainer _db = new PostgreSqlBuilder("postgres:17").Build();
    private readonly RabbitMqContainer _broker = new RabbitMqBuilder("rabbitmq:4-management").Build();

    /// <summary>Plays IdentityService: signs access tokens the service accepts.</summary>
    public TestTokens Tokens { get; } = new();

    public FakeNotificationSender Sender { get; } = new();

    /// <summary>A connection for the tests, which play OrderService.</summary>
    public IConnection Broker { get; private set; } = null!;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        Tokens.Configure(builder);
        builder.UseSetting("ConnectionStrings:NotificationDb", _db.GetConnectionString());
        builder.UseSetting("ConnectionStrings:RabbitMq", _broker.GetConnectionString());
        builder.UseSetting("RabbitMq:RetryDelay", "00:00:00.200");
        builder.UseSetting("RabbitMq:MaxDeliveryAttempts", MaxDeliveryAttempts.ToString());
        builder.UseSetting("Smtp:Host", "smtp.invalid"); // never used: the sender is replaced
        builder.ConfigureTestServices(services => services.AddSingleton<INotificationSender>(Sender));
    }

    public async Task InitializeAsync()
    {
        await Task.WhenAll(_db.StartAsync(), _broker.StartAsync());
        using (var scope = Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<NotificationDbContext>().Database.MigrateAsync();
        Broker = await new ConnectionFactory { Uri = new Uri(_broker.GetConnectionString()) }.CreateConnectionAsync();
    }

    public NotificationDbContext CreateDbContext() =>
        new(new DbContextOptionsBuilder<NotificationDbContext>().UseNpgsql(_db.GetConnectionString()).Options);

    async Task IAsyncLifetime.DisposeAsync()
    {
        await Broker.DisposeAsync();
        await base.DisposeAsync();
        Tokens.Dispose();
        await Task.WhenAll(_db.DisposeAsync().AsTask(), _broker.DisposeAsync().AsTask());
    }
}

[CollectionDefinition(Name)]
public sealed class NotificationApiCollection : ICollectionFixture<NotificationApiFactory>
{
    public const string Name = "NotificationApi";
}
