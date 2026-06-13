namespace WinSpark.Domain.Interfaces.Services;

public interface IAutomationReplayService
{
    Task<AutomationReplayDetail?> GetReplayAsync(string executionId, CancellationToken cancellationToken = default);
}

public sealed class AutomationReplayDetail
{
    public string ExecutionId { get; init; } = string.Empty;
    public string RuleName { get; init; } = string.Empty;
    public string Status { get; init; } = string.Empty;
    public string VerificationStatus { get; init; } = string.Empty;
    public int VerificationLevel { get; init; }
    public double VerificationConfidence { get; init; }
    public string? VerificationResult { get; init; }
    public string ActionResultsJson { get; init; } = "[]";
    public IReadOnlyList<AutomationReplayTimelineEntry> Timeline { get; init; } = [];
    public string ReplaySummary { get; init; } = string.Empty;
}

public sealed class AutomationReplayTimelineEntry
{
    public string Stage { get; init; } = string.Empty;
    public string Summary { get; init; } = string.Empty;
    public DateTime OccurredAtUtc { get; init; }
    public string? DetailsJson { get; init; }
}
