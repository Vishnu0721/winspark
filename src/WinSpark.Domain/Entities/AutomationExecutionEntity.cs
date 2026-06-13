namespace WinSpark.Domain.Entities;

public sealed class AutomationExecutionEntity
{
    public long Id { get; set; }
    public string ExecutionId { get; set; } = Guid.NewGuid().ToString("N");
    public long RuleId { get; set; }
    public string RuleName { get; set; } = string.Empty;
    public string Source { get; set; } = string.Empty;
    public string Status { get; set; } = AutomationExecutionStatus.Pending;
    public DateTime StartedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime? CompletedAtUtc { get; set; }
    public string? Error { get; set; }
    public string? VerificationResult { get; set; }
    public string VerificationStatus { get; set; } = AutomationVerificationStatus.Unknown;
    public int VerificationLevel { get; set; }
    public double VerificationConfidence { get; set; }
    public string ActionResultsJson { get; set; } = "[]";
}

public static class AutomationExecutionStatus
{
    public const string Pending = "Pending";
    public const string Running = "Running";
    public const string Completed = "Completed";
    public const string Failed = "Failed";
    public const string Unknown = "Unknown";
}

public static class AutomationVerificationStatus
{
    public const string Unknown = "Unknown";
    public const string Verified = "Verified";
    public const string Failed = "Failed";
}
