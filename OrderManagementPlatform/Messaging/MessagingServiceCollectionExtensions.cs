using Contracts.Messaging;
using Messaging.Consuming;
using Messaging.Outbox;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;

namespace Messaging;

public static class MessagingServiceCollectionExtensions
{
    /// <summary>
    /// Adds RabbitMQ messaging for one service: connection, outbox publisher for <typeparamref name="TDbContext"/>
    /// (which must call <see cref="OutboxExtensions.AddOutbox"/>), consumer, and a <c>rabbitmq</c> health check.
    /// Reads <c>ConnectionStrings:RabbitMq</c> and the <c>RabbitMq</c> section.
    /// </summary>
    public static MessagingBuilder AddRabbitMqMessaging<TDbContext>(
        this IServiceCollection services, IConfiguration configuration, string serviceName)
        where TDbContext : DbContext
    {
        services.AddOptions<RabbitMqOptions>()
            .Bind(configuration.GetSection(RabbitMqOptions.SectionName))
            .Configure(o => o.ServiceName = serviceName)
            .Validate(o => o.MaxDeliveryAttempts >= 1 && o.OutboxBatchSize >= 1 && o.RetryDelay > TimeSpan.Zero,
                "Invalid RabbitMq settings.");

        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton(sp => new RabbitMqConnection(
            configuration.GetConnectionString("RabbitMq")
                ?? throw new InvalidOperationException("Connection string 'RabbitMq' is not configured."),
            sp.GetRequiredService<IOptions<RabbitMqOptions>>()));
        services.AddSingleton<HandlerRegistry>();
        services.AddHostedService<OutboxPublisher<TDbContext>>();
        services.AddHostedService<RabbitMqConsumer>();

        // Degraded, not Unhealthy: the HTTP API still works without the broker, and the outbox catches up later.
        services.AddHealthChecks().AddCheck<RabbitMqHealthCheck>("rabbitmq", HealthStatus.Degraded);

        return new MessagingBuilder(services);
    }
}

public sealed class MessagingBuilder(IServiceCollection services)
{
    public IServiceCollection Services { get; } = services;

    /// <summary>Consumes <typeparamref name="TMessage"/> with <typeparamref name="THandler"/>; binds the service queue to its name.</summary>
    public MessagingBuilder AddHandler<TMessage, THandler>()
        where TMessage : IMessage
        where THandler : class, IMessageHandler<TMessage>
    {
        Services.AddScoped<IMessageHandler<TMessage>, THandler>();
        Services.AddSingleton(HandlerRegistration.For<TMessage>());
        return this;
    }
}

internal sealed class RabbitMqHealthCheck(RabbitMqConnection connection) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken ct = default)
    {
        try
        {
            var conn = await connection.GetAsync(ct);
            return conn.IsOpen
                ? HealthCheckResult.Healthy()
                : new HealthCheckResult(context.Registration.FailureStatus, "RabbitMQ connection is recovering.");
        }
        catch (Exception ex)
        {
            return new HealthCheckResult(context.Registration.FailureStatus, "RabbitMQ is unreachable.", ex);
        }
    }
}
