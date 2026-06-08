namespace WinSpark.Domain.Models.AI;

public sealed class EventAnalysisResult
{
    public string EventType { get; init; } = string.Empty;
    public string ProcessName { get; init; } = string.Empty;
    public string WindowTitle { get; init; } = string.Empty;
    public double ImportanceScore { get; init; }
    public double PriorityScore { get; init; }
    public IReadOnlyList<string> SuggestedActions { get; init; } = [];
    public string ContextSummary { get; init; } = string.Empty;
    public DateTime AnalyzedAtUtc { get; init; } = DateTime.UtcNow;
}
