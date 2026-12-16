using System.Text.Json;

namespace Contracts.Messaging;

/// <summary>
/// The one JSON format every service uses for message bodies, so publishers and consumers always agree:
/// camelCase property names, case-insensitive reading (System.Text.Json web defaults).
/// </summary>
public static class MessageJson
{
    /// <summary>Value of the AMQP <c>content_type</c> property.</summary>
    public const string ContentType = "application/json";

    public static JsonSerializerOptions Options { get; } = CreateOptions();

    public static byte[] Serialize<T>(T message) where T : IMessage =>
        JsonSerializer.SerializeToUtf8Bytes(message, Options);

    /// <summary>Reads a message body. Throws <see cref="JsonException"/> if the body is not a valid <typeparamref name="T"/>.</summary>
    public static T Deserialize<T>(ReadOnlySpan<byte> body) where T : IMessage =>
        JsonSerializer.Deserialize<T>(body, Options)
        ?? throw new JsonException($"Message body for '{T.Name}' was null.");

    private static JsonSerializerOptions CreateOptions()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        options.MakeReadOnly(populateMissingResolver: true);
        return options;
    }
}
