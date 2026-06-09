namespace WinSpark.Domain.Entities;

public sealed class ConversationSummaryEntity
{
    public long Id { get; init; }
    public string SummaryId { get; init; } = string.Empty;
    public string AgentId { get; init; } = string.Empty;
    public string ConversationTitle { get; init; } = string.Empty;
    public string Platform { get; init; } = string.Empty;
    public string Summary { get; init; } = string.Empty;
    public double PriorityScore { get; init; }
    public string ActionItemsJson { get; init; } = "[]";
    public string FollowUpsJson { get; init; } = "[]";
    public string RisksJson { get; init; } = "[]";
    public DateTime GeneratedAtUtc { get; init; } = DateTime.UtcNow;
}
