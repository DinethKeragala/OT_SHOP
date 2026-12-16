using System.Collections.Concurrent;
using Contracts.Inventory;
using Messaging.Consuming;
using Messaging.Outbox;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using RabbitMQ.Client;
using Testcontainers.PostgreSql;
using Testcontainers.RabbitMq;

namespace Messaging.IntegrationTests;

public sealed class TestDbContext(DbContextOptions<TestDbContext> options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder) => modelBuilder.AddOutbox();
}

/// <summary>Records what the test handler saw, per order id.</summary>
public sealed class Probe
{
    public ConcurrentDictionary<Guid, ConcurrentQueue<int>> Attempts { get; } = new();
    public ConcurrentDictionary<Guid, bool> Succeeded { get; } = new();
}

/// <summary>
/// Behaviour is chosen by the message's Reason: "ok", "fail-N" (fail the first N attempts), "always-fail", "poison".
/// </summary>
public sealed class ReleaseInventoryTestHandler(Probe probe) : IMessageHandler<ReleaseInventory>
{
    public Task HandleAsync(ReleaseInventory message, MessageContext context, CancellationToken ct)
    {
        probe.Attempts.GetOrAdd(message.OrderId, _ => new()).Enqueue(context.Attempt);

        if (message.Reason == "poison") throw new PoisonMessageException("Cannot ever work.");
        if (message.Reason == "always-fail") throw new InvalidOperationException("Still broken.");
        if (message.Reason.StartsWith("fail-") && context.Attempt <= int.Parse(message.Reason[5..]))
            throw new TimeoutException($"Transient failure on attempt {context.Attempt}.");

        probe.Succeeded[message.OrderId] = true;
        return Task.CompletedTask;
    }
}

/// <summary>A generic host using the messaging library against throwaway PostgreSQL and RabbitMQ containers.</summary>
public sealed class MessagingFixture : IAsyncLifetime
{
    public const string ServiceName = "msgtest";
    public const int MaxAttempts = 3;

    private readonly PostgreSqlContainer _db = new PostgreSqlBuilder("postgres:17").Build();
    private readonly RabbitMqContainer _broker = new RabbitMqBuilder("rabbitmq:4-management").Build();
    private IHost _host = null!;

    public IServiceProvider Services => _host.Services;
    public Probe Probe => Services.GetRequiredService<Probe>();
    public IConnection Connection { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        await Task.WhenAll(_db.StartAsync(), _broker.StartAsync());

        var builder = Host.CreateApplicationBuilder();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:RabbitMq"] = _broker.GetConnectionString(),
            ["RabbitMq:RetryDelay"] = "00:00:00.200",
            ["RabbitMq:MaxDeliveryAttempts"] = MaxAttempts.ToString(),
            ["RabbitMq:OutboxPollInterval"] = "00:00:00.100",
            ["RabbitMq:ReconnectDelay"] = "00:00:00.500",
        });
        builder.Services.AddDbContext<TestDbContext>(o => o.UseNpgsql(_db.GetConnectionString()));
        builder.Services.AddSingleton<Probe>();
        builder.Services.AddRabbitMqMessaging<TestDbContext>(builder.Configuration, ServiceName)
            .AddHandler<ReleaseInventory, ReleaseInventoryTestHandler>();
        _host = builder.Build();

        await using (var scope = _host.Services.CreateAsyncScope())
            await scope.ServiceProvider.GetRequiredService<TestDbContext>().Database.EnsureCreatedAsync();

        await _host.StartAsync();
        Connection = await new ConnectionFactory { Uri = new Uri(_broker.GetConnectionString()) }.CreateConnectionAsync();
        await WaitUntilAsync(async () =>
        {
            await using var channel = await Connection.CreateChannelAsync();
            return await channel.ConsumerCountAsync(QueueNames.Main(ServiceName)) > 0;
        }, "the service never started consuming");
    }

    public TestDbContext CreateDbContext() => Services.CreateScope().ServiceProvider.GetRequiredService<TestDbContext>();

    /// <summary>Polls until the condition holds (messaging is asynchronous).</summary>
    public static async Task WaitUntilAsync(Func<Task<bool>> condition, string what, int timeoutSeconds = 20)
    {
        var deadline = DateTime.UtcNow.AddSeconds(timeoutSeconds);
        while (DateTime.UtcNow < deadline)
        {
            try
            {
                if (await condition()) return;
            }
            catch (RabbitMQ.Client.Exceptions.OperationInterruptedException)
            {
                // queue not declared yet
            }
            await Task.Delay(100);
        }
        throw new TimeoutException($"Timed out: {what}.");
    }

    public async Task DisposeAsync()
    {
        await Connection.DisposeAsync();
        await _host.StopAsync();
        _host.Dispose();
        await Task.WhenAll(_db.DisposeAsync().AsTask(), _broker.DisposeAsync().AsTask());
    }
}

[CollectionDefinition(Name)]
public sealed class MessagingCollection : ICollectionFixture<MessagingFixture>
{
    public const string Name = "Messaging";
}
