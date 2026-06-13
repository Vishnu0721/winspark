namespace WinSpark.Domain.Models.AI;

public sealed class WorkflowInsight
{
    public string InsightId { get; init; } = Guid.NewGuid().ToString("N");
    public string Name { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public double Confidence { get; init; }
    public IReadOnlyList<string> Steps { get; init; } = [];
    public DateTime FirstSeenUtc { get; init; } = DateTime.UtcNow;
    public DateTime LastSeenUtc { get; init; } = DateTime.UtcNow;
    public int Occurrences { get; init; } = 1;
    public string? AiReasoning { get; init; }
}
