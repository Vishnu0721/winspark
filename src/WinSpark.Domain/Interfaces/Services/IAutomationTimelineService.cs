namespace WinSpark.Domain.Interfaces.Services;

public interface IAutomationTimelineService
{
    Task RecordAsync(
        string stage,
        string summary,
        string? executionId = null,
        long? ruleId = null,
        string? detailsJson = null,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<AutomationTimelineEntry>> GetRecentAsync(int limit = 100, CancellationToken cancellationToken = default);
}

public sealed class AutomationTimelineEntry
{
    public string EventId { get; init; } = string.Empty;
    public string? ExecutionId { get; init; }
    public long? RuleId { get; init; }
    public string Stage { get; init; } = string.Empty;
    public string Summary { get; init; } = string.Empty;
    public string? DetailsJson { get; init; }
    public DateTime OccurredAtUtc { get; init; }
}
