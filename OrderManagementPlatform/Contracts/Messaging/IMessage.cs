namespace Contracts.Messaging;

/// <summary>
/// A message sent between services over RabbitMQ (see docs: Messaging, ADR-0006).
/// Messages are plain data. Change them only by adding optional fields; a breaking change gets a new <see cref="Name"/>.
/// </summary>
public interface IMessage
{
    /// <summary>
    /// Stable message name, for example <c>inventory.reserve</c>. Used as the AMQP routing key and as the AMQP
    /// <c>type</c> property, from which consumers pick the type to deserialize. Never rename an existing one.
    /// </summary>
    static abstract string Name { get; }

    /// <summary>The order this message belongs to. Sent as the AMQP <c>correlation_id</c> to trace one order through the saga.</summary>
    Guid OrderId { get; }
}

/// <summary>
/// An instruction to one service, which owns the data it changes. Sent by the saga orchestrator (OrderService)
/// to the <see cref="Exchanges.Commands"/> exchange; exactly one service consumes it.
/// </summary>
public interface ICommand : IMessage;

/// <summary>
/// A fact that already happened in the publishing service. Published to the <see cref="Exchanges.Events"/>
/// exchange; any number of services may subscribe.
/// </summary>
public interface IEvent : IMessage;
