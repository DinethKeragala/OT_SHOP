using System.Reflection;
using System.Text.RegularExpressions;
using Contracts.Messaging;

namespace Contracts.Tests;

/// <summary>Guards the conventions every message contract must follow (docs: Messaging).</summary>
public class ContractConventionTests
{
    private static readonly Type[] MessageTypes = typeof(IMessage).Assembly.GetTypes()
        .Where(t => t is { IsClass: true, IsAbstract: false } && typeof(IMessage).IsAssignableFrom(t))
        .ToArray();

    public static TheoryData<Type> AllMessages() => new(MessageTypes);

    private static string NameOf(Type t) =>
        (string)t.GetProperty(nameof(IMessage.Name), BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!;

    // Contracts.Inventory -> "inventory", Contracts.Orders -> "order"
    private static readonly Dictionary<string, string> OwnerPrefix = new()
    {
        ["Contracts.Inventory"] = "inventory",
        ["Contracts.Payment"] = "payment",
        ["Contracts.Orders"] = "order",
    };

    [Fact]
    public void Contracts_assembly_defines_messages() => Assert.NotEmpty(MessageTypes);

    [Fact]
    public void Message_names_are_unique()
    {
        var duplicates = MessageTypes.GroupBy(NameOf).Where(g => g.Count() > 1).Select(g => g.Key);
        Assert.Empty(duplicates);
    }

    [Theory]
    [MemberData(nameof(AllMessages))]
    public void Message_is_a_sealed_record_that_is_either_a_command_or_an_event(Type type)
    {
        Assert.True(type.IsSealed, $"{type.Name} should be sealed.");
        Assert.NotNull(type.GetMethod("<Clone>$")); // compiler-generated for records
        Assert.True(typeof(ICommand).IsAssignableFrom(type) ^ typeof(IEvent).IsAssignableFrom(type),
            $"{type.Name} must implement exactly one of ICommand or IEvent.");
    }

    [Theory]
    [MemberData(nameof(AllMessages))]
    public void Message_name_is_lowercase_and_starts_with_the_owning_service(Type type)
    {
        var name = NameOf(type);

        Assert.Matches(new Regex("^[a-z]+\\.[a-z]+(-[a-z]+)*$"), name);
        // Commands are named after the service that handles them, events after the service that publishes them;
        // both are the service whose namespace defines the contract.
        Assert.StartsWith(OwnerPrefix[type.Namespace!] + ".", name);
    }

    [Theory]
    [MemberData(nameof(AllMessages))]
    public void Message_carries_the_order_id_used_as_correlation_id(Type type)
    {
        var orderId = type.GetProperty("OrderId");
        Assert.True(orderId?.PropertyType == typeof(Guid), $"{type.Name} needs a Guid OrderId property.");
    }

    [Fact]
    public void Commands_and_events_go_to_separate_exchanges()
    {
        Assert.Equal(Exchanges.Commands, Exchanges.For<Contracts.Inventory.ReserveInventory>());
        Assert.Equal(Exchanges.Events, Exchanges.For<Contracts.Inventory.InventoryReserved>());
    }
}
