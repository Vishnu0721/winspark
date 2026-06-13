namespace WinSpark.Domain.Entities;

public sealed class WorkflowInsightEntity
{
    public long Id { get; init; }
    public string InsightId { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public double Confidence { get; init; }
    public string StepsJson { get; init; } = "[]";
    public DateTime FirstSeenUtc { get; init; } = DateTime.UtcNow;
    public DateTime LastSeenUtc { get; init; } = DateTime.UtcNow;
    public int Occurrences { get; init; } = 1;
    public string? AiReasoning { get; init; }
}
