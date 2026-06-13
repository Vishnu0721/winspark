namespace WinSpark.Domain.Models.Connectors;

public sealed class ConnectorValidationRunResult
{
    public string ConnectorId { get; init; } = string.Empty;
    public string TestName { get; init; } = string.Empty;
    public string RunId { get; init; } = string.Empty;
    public bool Success { get; init; }
    public HarnessStepStatus Status { get; init; } = HarnessStepStatus.Pass;
    public string? FailureReason { get; init; }
    public double ExecutionTimeMs { get; init; }
    public string? SelectorUsed { get; init; }
    public string? StrategyUsed { get; init; }
    public string? EvidenceSummary { get; init; }
    public bool ProvenSuccess { get; init; }
    public bool ClaimedSuccess { get; init; }
    public DateTime RanAtUtc { get; init; } = DateTime.UtcNow;
}

public sealed class ConnectorValidationSummary
{
    public string ConnectorId { get; init; } = string.Empty;
    public string DisplayName { get; init; } = string.Empty;
    public int TotalRuns { get; init; }
    public int SuccessfulRuns { get; init; }
    public int FailedRuns { get; init; }
    public double SuccessPercentage { get; init; }
    public double AverageExecutionTimeMs { get; init; }
    public double AverageVerificationTimeMs { get; init; }
}

public sealed class ReliabilityHealthReport
{
    public double MonitoringScore { get; init; }
    public double ExecutionScore { get; init; }
    public double VerificationScore { get; init; }
    public double OverallReliability { get; init; }
    public string Summary { get; init; } = string.Empty;
    public DateTime GeneratedAtUtc { get; init; } = DateTime.UtcNow;
}

public static class VerificationLevels
{
    public const int TextInserted = 1;
    public const int SendTriggered = 2;
    public const int MessageInChat = 3;
    public const int TimestampUpdated = 4;
    public const int ConversationUpdated = 5;

    public const int MessageInserted = TextInserted;
    public const int MessageSent = SendTriggered;
    public const int RecipientResponded = 3;
    public const int WorkflowCompleted = 5;

    public static string GetLevelName(int level) => level switch
    {
        TextInserted => "Text Inserted",
        SendTriggered => "Send Triggered",
        MessageInChat => "Message Appears In Chat",
        TimestampUpdated => "Message Timestamp Updated",
        ConversationUpdated => "Conversation Updated",
        _ => "Unknown"
    };

    public static double GetConfidence(int level) => level switch
    {
        TextInserted => 0.75,
        SendTriggered => 0.85,
        MessageInChat => 0.92,
        TimestampUpdated => 0.95,
        ConversationUpdated => 0.98,
        _ => 0.5
    };
}
