namespace SupportService.Messaging;

public sealed record SummaryEvent(
    Guid EventId,
    string EventType,
    DateTime OccurredAtUtc
);