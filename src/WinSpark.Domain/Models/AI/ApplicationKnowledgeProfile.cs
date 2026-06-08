namespace WinSpark.Domain.Models.AI;

public sealed class ApplicationKnowledgeProfile
{
    public string ProcessName { get; init; } = string.Empty;
    public string FriendlyName { get; init; } = string.Empty;
    public string ApplicationPurpose { get; init; } = string.Empty;
    public IReadOnlyList<string> ObservedPatterns { get; init; } = [];
    public IReadOnlyList<string> CommonControls { get; init; } = [];
    public IReadOnlyList<string> CommonUserActions { get; init; } = [];
    public ApplicationUsageStatistics UsageStatistics { get; init; } = new();
    public IReadOnlyList<BehaviorHistoryEntry> BehaviorHistory { get; init; } = [];
    public DateTime UpdatedAtUtc { get; init; } = DateTime.UtcNow;
}

public sealed class ApplicationUsageStatistics
{
    public int TotalWindowOpens { get; init; }
    public int TotalActivations { get; init; }
    public int TotalNotifications { get; init; }
    public TimeSpan TotalActiveTime { get; init; }
    public IReadOnlyDictionary<string, int> HourlyUsage { get; init; } = new Dictionary<string, int>();
}

public sealed class BehaviorHistoryEntry
{
    public string Action { get; init; } = string.Empty;
    public string Context { get; init; } = string.Empty;
    public DateTime OccurredAtUtc { get; init; }
}
