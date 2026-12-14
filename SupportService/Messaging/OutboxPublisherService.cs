using Microsoft.EntityFrameworkCore;
using SupportService.Data;

namespace SupportService.Messaging;

public sealed class OutboxPublisherService : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly RabbitMqPublisher _publisher;
    private readonly ILogger<OutboxPublisherService> _logger;

    public OutboxPublisherService(
        IServiceScopeFactory scopeFactory,
        RabbitMqPublisher publisher,
        ILogger<OutboxPublisherService> logger)
    {
        _scopeFactory = scopeFactory;
        _publisher = publisher;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(
        CancellationToken stoppingToken)
    {
        _logger.LogInformation(
            "Outbox publisher started");

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var scope =
                    _scopeFactory.CreateAsyncScope();

                var db = scope.ServiceProvider
                    .GetRequiredService<AppDbContext>();

                var messages = await db.SummaryOutbox
                    .Where(x => x.PublishedAtUtc == null)
                    .OrderBy(x => x.OccurredAtUtc)
                    .ThenBy(x => x.EventId)
                    .Take(100)
                    .ToListAsync(stoppingToken);

                foreach (var message in messages)
                {
                    var summaryEvent = new SummaryEvent(
                        message.EventId,
                        message.EventType,
                        message.OccurredAtUtc);

                    await _publisher.PublishAsync(
                        summaryEvent,
                        stoppingToken);

                    message.PublishedAtUtc = DateTime.UtcNow;

                    await db.SaveChangesAsync(stoppingToken);

                    _logger.LogInformation(
                        "Outbox event published: {EventId}, {EventType}",
                        message.EventId,
                        message.EventType);
                }

                if (messages.Count == 0)
                {
                    await Task.Delay(
                        250, stoppingToken);
                }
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
                    "Outbox publishing failed. Retrying in 2 seconds");

                try
                {
                    await Task.Delay(
                        2000, stoppingToken);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }

        _logger.LogInformation(
            "Outbox publisher stopped");
    }
}