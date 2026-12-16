using Contracts.Messaging;
using RabbitMQ.Client;

namespace Messaging;

/// <summary>Queue names of a service (docs: Messaging).</summary>
public static class QueueNames
{
    /// <summary>Where the service's commands and subscribed events arrive.</summary>
    public static string Main(string service) => $"{service}-service";

    /// <summary>Failed messages wait here, then expire back into the main queue.</summary>
    public static string Retry(string service) => $"{service}-service.retry";

    /// <summary>Messages that failed every attempt or can never succeed; inspected by a person.</summary>
    public static string DeadLetter(string service) => $"{service}-service.dlq";
}

/// <summary>Declares exchanges and queues. Every declaration is idempotent, so services run it on each start.</summary>
public static class Topology
{
    public static async Task DeclareExchangesAsync(IChannel channel, CancellationToken ct)
    {
        await channel.ExchangeDeclareAsync(Exchanges.Commands, ExchangeType.Topic, durable: true, cancellationToken: ct);
        await channel.ExchangeDeclareAsync(Exchanges.Events, ExchangeType.Topic, durable: true, cancellationToken: ct);
    }

    /// <summary>
    /// Main queue bound to the handled message names, a retry queue that dead-letters expired messages back into the
    /// main queue (the delay is set per message), and a dead-letter queue.
    /// </summary>
    public static async Task DeclareServiceQueuesAsync(
        IChannel channel, string service, IEnumerable<(string Exchange, string RoutingKey)> bindings, CancellationToken ct)
    {
        var main = QueueNames.Main(service);

        await channel.QueueDeclareAsync(QueueNames.DeadLetter(service), durable: true, exclusive: false, autoDelete: false,
            cancellationToken: ct);
        await channel.QueueDeclareAsync(QueueNames.Retry(service), durable: true, exclusive: false, autoDelete: false,
            arguments: new Dictionary<string, object?>
            {
                ["x-dead-letter-exchange"] = "", // the default exchange routes by queue name
                ["x-dead-letter-routing-key"] = main,
            },
            cancellationToken: ct);
        await channel.QueueDeclareAsync(main, durable: true, exclusive: false, autoDelete: false, cancellationToken: ct);

        foreach (var (exchange, routingKey) in bindings)
            await channel.QueueBindAsync(main, exchange, routingKey, cancellationToken: ct);
    }
}
