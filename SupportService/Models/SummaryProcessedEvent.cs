namespace SupportService.Models;

public sealed class SummaryProcessedEvent
{
    public Guid EventId { get; set; }

    public string EventType { get; set; } = string.Empty;

    public DateTime ProcessedAtUtc { get; set; }
}