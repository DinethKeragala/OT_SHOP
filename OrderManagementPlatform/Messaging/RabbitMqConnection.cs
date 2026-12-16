using Microsoft.Extensions.Options;
using RabbitMQ.Client;

namespace Messaging;

/// <summary>
/// The service's single connection to the broker, opened on first use. The client library reconnects it
/// automatically and restores channels, queues and consumers after a network failure.
/// </summary>
public sealed class RabbitMqConnection(string connectionString, IOptions<RabbitMqOptions> options) : IAsyncDisposable
{
    private readonly SemaphoreSlim _lock = new(1, 1);
    private IConnection? _connection;

    public bool IsOpen => _connection?.IsOpen == true;

    /// <summary>Returns the connection, opening it if needed. Throws if the broker cannot be reached.</summary>
    public async Task<IConnection> GetAsync(CancellationToken ct)
    {
        if (_connection is not null) return _connection;

        await _lock.WaitAsync(ct);
        try
        {
            if (_connection is not null) return _connection;

            var factory = new ConnectionFactory
            {
                Uri = new Uri(connectionString),
                ClientProvidedName = QueueNames.Main(options.Value.ServiceName),
                AutomaticRecoveryEnabled = true,
                TopologyRecoveryEnabled = true,
            };
            _connection = await factory.CreateConnectionAsync(ct);
            return _connection;
        }
        finally
        {
            _lock.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_connection is not null)
            await _connection.DisposeAsync();
        _lock.Dispose();
    }
}
