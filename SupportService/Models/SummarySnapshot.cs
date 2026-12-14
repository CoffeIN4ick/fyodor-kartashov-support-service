namespace SupportService.Models;

public sealed class SummarySnapshot
{
    public int Id { get; set; } = 1;

    public string Json { get; set; } = string.Empty;

    public DateTime UpdatedAtUtc { get; set; }

    public long Version { get; set; }
}