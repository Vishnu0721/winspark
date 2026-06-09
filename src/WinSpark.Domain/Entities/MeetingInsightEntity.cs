namespace WinSpark.Domain.Entities;

public sealed class MeetingInsightEntity
{
    public long Id { get; init; }
    public string InsightId { get; init; } = string.Empty;
    public string AgentId { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public string Platform { get; init; } = string.Empty;
    public DateTime? ScheduledAtUtc { get; init; }
    public string Status { get; init; } = string.Empty;
    public string InsightType { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public double Confidence { get; init; }
    public DateTime GeneratedAtUtc { get; init; } = DateTime.UtcNow;
}
