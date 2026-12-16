using System.Text.Json;
using Contracts.Messaging;
using Microsoft.Extensions.DependencyInjection;

namespace Messaging.Consuming;

/// <summary>A registered handler: what to bind, and how to deserialize and call it.</summary>
public sealed record HandlerRegistration(
    string Name,
    string Exchange,
    Func<IServiceProvider, ReadOnlyMemory<byte>, MessageContext, CancellationToken, Task> Dispatch)
{
    public static HandlerRegistration For<TMessage>() where TMessage : IMessage =>
        new(TMessage.Name, Exchanges.For<TMessage>(), async (services, body, context, ct) =>
        {
            TMessage message;
            try
            {
                message = MessageJson.Deserialize<TMessage>(body.Span);
            }
            catch (JsonException ex)
            {
                throw new PoisonMessageException($"Body is not a valid '{TMessage.Name}' message: {ex.Message}", ex);
            }

            await services.GetRequiredService<IMessageHandler<TMessage>>().HandleAsync(message, context, ct);
        });
}

/// <summary>All handlers of the service, by message name.</summary>
public sealed class HandlerRegistry(IEnumerable<HandlerRegistration> registrations)
{
    private readonly Dictionary<string, HandlerRegistration> _byName = registrations.ToDictionary(r => r.Name);

    public IReadOnlyCollection<HandlerRegistration> All => _byName.Values;

    public bool TryGet(string name, out HandlerRegistration registration) =>
        _byName.TryGetValue(name, out registration!);
}
