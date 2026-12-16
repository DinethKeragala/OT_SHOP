namespace Contracts.Messaging;

/// <summary>The two RabbitMQ topic exchanges. Each consuming service binds its own durable queue to the names it handles.</summary>
public static class Exchanges
{
    /// <summary>Commands, routed by name (for example <c>inventory.reserve</c>) to the one owning service.</summary>
    public const string Commands = "otshop.commands";

    /// <summary>Events, routed by name (for example <c>inventory.reserved</c>) to every subscribed service.</summary>
    public const string Events = "otshop.events";

    /// <summary>The exchange a message type is published to: commands and events are kept apart.</summary>
    public static string For<T>() where T : IMessage =>
        typeof(ICommand).IsAssignableFrom(typeof(T)) ? Commands : Events;
}
