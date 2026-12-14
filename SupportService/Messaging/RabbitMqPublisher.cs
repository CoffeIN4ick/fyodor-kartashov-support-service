using System.Text.Json;
using RabbitMQ.Client;

namespace SupportService.Messaging;

public sealed class RabbitMqPublisher : IAsyncDisposable
{
    public const string QueueName =
        "fyodor_kartashov.summary.events";

    private readonly ConnectionFactory _factory;

    private readonly SemaphoreSlim _gate = new(1, 1);

    private IConnection? _connection;
    private IChannel? _channel;

    public RabbitMqPublisher(IConfiguration configuration)
    {
        _factory = new ConnectionFactory
        {
            HostName =
                configuration["RabbitMQ:HostName"]
                ?? "localhost",

            Port = 5672,

            UserName =
                configuration["RabbitMQ:UserName"]
                ?? "support",

            Password =
                configuration["RabbitMQ:Password"]
                ?? throw new InvalidOperationException(
                    "RabbitMQ password is not configured"),

            AutomaticRecoveryEnabled = false
        };
    }

    private async Task EnsureChannelAsync(
        CancellationToken cancellationToken)
    {
        if (_connection is null || !_connection.IsOpen)
        {
            if (_channel is not null)
            {
                await _channel.DisposeAsync();
                _channel = null;
            }

            if (_connection is not null)
            {
                await _connection.DisposeAsync();
            }

            _connection = await _factory
                .CreateConnectionAsync(
                    cancellationToken);
        }

        if (_channel is not null && _channel.IsOpen)
        {
            return;
        }

        if (_channel is not null)
        {
            await _channel.DisposeAsync();
            _channel = null;
        }

        var options = new CreateChannelOptions(
            publisherConfirmationsEnabled: true,
            publisherConfirmationTrackingEnabled: true
        );

        _channel = await _connection.CreateChannelAsync(
            options,
            cancellationToken);

        await _channel.QueueDeclareAsync(
            queue: QueueName,
            durable: true,
            exclusive: false,
            autoDelete: false,
            arguments: null,
            cancellationToken: cancellationToken);
    }

    public async Task PublishAsync(
        SummaryEvent message,
        CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);

        try
        {
            await EnsureChannelAsync(cancellationToken);

            var body =
                JsonSerializer.SerializeToUtf8Bytes(message);

            var properties = new BasicProperties
            {
                Persistent = true,

                ContentType = "application/json",

                MessageId = message.EventId.ToString(),

                Type = message.EventType
            };

            await _channel!.BasicPublishAsync(
                exchange: string.Empty,
                routingKey: QueueName,
                mandatory: true,
                basicProperties: properties,
                body: body,
                cancellationToken: cancellationToken);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_channel is not null)
        {
            await _channel.DisposeAsync();
        }

        if (_connection is not null)
        {
            await _connection.DisposeAsync();
        }

        _gate.Dispose();
    }
}