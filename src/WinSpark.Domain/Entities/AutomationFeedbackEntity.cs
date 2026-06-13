namespace WinSpark.Domain.Entities;

public sealed class AutomationFeedbackEntity
{
    public long Id { get; init; }
    public string FeedbackId { get; init; } = Guid.NewGuid().ToString("N");
    public string FeedbackType { get; init; } = string.Empty;
    public string ReferenceId { get; init; } = string.Empty;
    public string Summary { get; init; } = string.Empty;
    public string? DetailsJson { get; init; }
    public DateTime RecordedAtUtc { get; init; } = DateTime.UtcNow;
}

public static class AutomationFeedbackType
{
    public const string RuleAccepted = "rule_accepted";
    public const string RuleRejected = "rule_rejected";
    public const string AutomationSuccess = "automation_success";
    public const string AutomationFailed = "automation_failed";
    public const string WorkflowFrequent = "workflow_frequent";
}
