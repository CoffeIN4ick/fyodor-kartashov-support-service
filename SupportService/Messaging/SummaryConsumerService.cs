using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using SupportService.Data;
using SupportService.Models;
using SupportService.Services;

namespace SupportService.Messaging;

public sealed class SummaryConsumerService : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<SummaryConsumerService> _logger;
    private readonly ConnectionFactory _factory;
    private readonly TimeSpan _refreshInterval;

    private static readonly JsonSerializerOptions JsonOptions =
        new(JsonSerializerDefaults.Web);

    public SummaryConsumerService(
        IServiceScopeFactory scopeFactory,
        IConfiguration configuration,
        ILogger<SummaryConsumerService> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;

        _refreshInterval = TimeSpan.FromSeconds(
            Math.Max(1, configuration.GetValue(
                "Summary:RefreshSeconds", 30)));

        _factory = new ConnectionFactory
        {
            HostName = configuration["RabbitMQ:HostName"]
                ?? "localhost",

            Port = 5672,

            UserName = configuration["RabbitMQ:UserName"]
                ?? "support",

            Password = configuration["RabbitMQ:Password"]
                ?? throw new InvalidOperationException(
                    "RabbitMQ password is not configured"),

            AutomaticRecoveryEnabled = false
        };
    }

    protected override async Task ExecuteAsync(
        CancellationToken stoppingToken)
    {
        _logger.LogInformation("Summary consumer started");

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                // Создаём начальную сводку, если её ещё нет
                await UpdateSnapshotAsync(
                    Array.Empty<SummaryEvent>(),
                    false,
                    stoppingToken);

                await ConsumeAsync(stoppingToken);
            }
            catch (OperationCanceledException)
                when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                _logger.LogWarning(
                    exception,
                    "Summary consumer failed. Retrying in 2 seconds");

                try
                {
                    await Task.Delay(2000, stoppingToken);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }

        _logger.LogInformation("Summary consumer stopped");
    }

    private async Task ConsumeAsync(
        CancellationToken cancellationToken)
    {
        await using var connection =
            await _factory.CreateConnectionAsync(
                cancellationToken);

        await using var channel =
            await connection.CreateChannelAsync(
                cancellationToken: cancellationToken);

        await channel.QueueDeclareAsync(
            queue: RabbitMqPublisher.QueueName,
            durable: true,
            exclusive: false,
            autoDelete: false,
            arguments: null,
            cancellationToken: cancellationToken);

        await channel.BasicQosAsync(
            prefetchSize: 0,
            prefetchCount: 100,
            global: false,
            cancellationToken: cancellationToken);

        var inbox = System.Threading.Channels.Channel
            .CreateUnbounded<(ulong Tag, byte[] Body)>();

        var consumer =
            new AsyncEventingBasicConsumer(channel);

        consumer.ReceivedAsync += (_, args) =>
        {
            inbox.Writer.TryWrite((
                args.DeliveryTag,
                args.Body.ToArray()));

            return Task.CompletedTask;
        };

        await channel.BasicConsumeAsync(
            queue: RabbitMqPublisher.QueueName,
            autoAck: false,
            consumer: consumer,
            cancellationToken: cancellationToken);

        _logger.LogInformation(
            "Connected to summary events queue");

        var lastRefresh = DateTime.UtcNow;

        while (!cancellationToken.IsCancellationRequested
               && channel.IsOpen)
        {
            await Task.Delay(100, cancellationToken);

            var batch =
                new List<(ulong Tag, SummaryEvent Event)>();

            for (var i = 0; i < 100; i++)
            {
                if (!inbox.Reader.TryRead(out var delivery))
                {
                    break;
                }

                SummaryEvent? message;

                try
                {
                    message = JsonSerializer
                        .Deserialize<SummaryEvent>(
                            delivery.Body);
                }
                catch (JsonException)
                {
                    message = null;
                }

                if (message is null ||
                    message.EventId == Guid.Empty ||
                    string.IsNullOrWhiteSpace(message.EventType) ||
                    message.EventType.Length > 100)
                {
                    _logger.LogWarning(
                        "Invalid summary event rejected");

                    await channel.BasicRejectAsync(
                        delivery.Tag,
                        requeue: false,
                        cancellationToken: cancellationToken);

                    continue;
                }

                batch.Add((delivery.Tag, message));
            }

            var periodicRefresh =
                DateTime.UtcNow - lastRefresh
                >= _refreshInterval;

            if (batch.Count == 0 && !periodicRefresh)
            {
                continue;
            }

            var refreshed = await UpdateSnapshotAsync(
                batch.Select(x => x.Event).ToArray(),
                periodicRefresh,
                cancellationToken);

            if (refreshed)
            {
                lastRefresh = DateTime.UtcNow;
            }

            // Подтверждаем сообщения только после записи в БД
            foreach (var delivery in batch)
            {
                await channel.BasicAckAsync(
                    delivery.Tag,
                    multiple: false,
                    cancellationToken: cancellationToken);
            }
        }

        if (!cancellationToken.IsCancellationRequested)
        {
            throw new InvalidOperationException(
                "RabbitMQ channel closed");
        }
    }

    private async Task<bool> UpdateSnapshotAsync(
        IReadOnlyCollection<SummaryEvent> events,
        bool forceRefresh,
        CancellationToken cancellationToken)
    {
        await using var scope =
            _scopeFactory.CreateAsyncScope();

        var db = scope.ServiceProvider
            .GetRequiredService<AppDbContext>();

        await using var transaction =
            await db.Database.BeginTransactionAsync(
                IsolationLevel.RepeatableRead,
                cancellationToken);

        var uniqueEvents = events
            .DistinctBy(x => x.EventId)
            .ToList();

        var eventIds = uniqueEvents
            .Select(x => x.EventId)
            .ToArray();

        var processedIds = await db.SummaryProcessedEvents
            .Where(x => eventIds.Contains(x.EventId))
            .Select(x => x.EventId)
            .ToListAsync(cancellationToken);

        var processedSet = processedIds.ToHashSet();

        var newEvents = uniqueEvents
            .Where(x => !processedSet.Contains(x.EventId))
            .ToList();

        foreach (var duplicate in uniqueEvents
                     .Where(x => processedSet.Contains(x.EventId)))
        {
            _logger.LogInformation(
                "Duplicate event skipped: {EventId}",
                duplicate.EventId);
        }

        var snapshot = await db.SummarySnapshots
            .FirstOrDefaultAsync(
                x => x.Id == 1,
                cancellationToken);

        if (snapshot is not null &&
            newEvents.Count == 0 &&
            !forceRefresh)
        {
            await transaction.CommitAsync(
                cancellationToken);

            return false;
        }

        var summary = await SummaryCalculator.CalculateAsync(
            db,
            cancellationToken);

        if (snapshot is null)
        {
            snapshot = new SummarySnapshot
            {
                Id = 1
            };

            db.SummarySnapshots.Add(snapshot);
        }

        snapshot.Json = JsonSerializer.Serialize(
            summary, JsonOptions);

        snapshot.UpdatedAtUtc = DateTime.UtcNow;
        snapshot.Version++;

        foreach (var message in newEvents)
        {
            db.SummaryProcessedEvents.Add(
                new SummaryProcessedEvent
                {
                    EventId = message.EventId,
                    EventType = message.EventType,
                    ProcessedAtUtc = DateTime.UtcNow
                });
        }

        await db.SaveChangesAsync(cancellationToken);

        await transaction.CommitAsync(cancellationToken);

        _logger.LogInformation(
            "Summary snapshot updated. Version: {Version}. " +
            "Processed events: {Count}",
            snapshot.Version,
            newEvents.Count);

        return true;
    }
}