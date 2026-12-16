namespace Messaging;

/// <summary>Messaging settings, bound from the <c>RabbitMq</c> configuration section. The broker address is <c>ConnectionStrings:RabbitMq</c>.</summary>
public sealed class RabbitMqOptions
{
    public const string SectionName = "RabbitMq";

    /// <summary>Short service name, for example <c>inventory</c>. Its queues are <c>inventory-service</c>, <c>.retry</c> and <c>.dlq</c>.</summary>
    public string ServiceName { get; set; } = "";

    /// <summary>Messages the broker hands to this service before it acknowledges earlier ones.</summary>
    public ushort PrefetchCount { get; set; } = 16;

    /// <summary>Tries per message, the first one included. After the last failure the message goes to the dead-letter queue.</summary>
    public int MaxDeliveryAttempts { get; set; } = 5;

    /// <summary>Wait in the retry queue before a failed message is delivered again.</summary>
    public TimeSpan RetryDelay { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>How often the outbox publisher looks for unsent messages.</summary>
    public TimeSpan OutboxPollInterval { get; set; } = TimeSpan.FromSeconds(1);

    public int OutboxBatchSize { get; set; } = 50;

    /// <summary>How long sent outbox rows are kept (for troubleshooting) before they are deleted.</summary>
    public TimeSpan OutboxRetention { get; set; } = TimeSpan.FromDays(7);

    /// <summary>Wait before trying again to reach the broker when it is down.</summary>
    public TimeSpan ReconnectDelay { get; set; } = TimeSpan.FromSeconds(5);
}
