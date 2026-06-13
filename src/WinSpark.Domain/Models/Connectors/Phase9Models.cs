namespace WinSpark.Domain.Models.Connectors;

public sealed class UnifiedSelectorRecord
{
    public string SelectorId { get; set; } = Guid.NewGuid().ToString("N");
    public string ConnectorId { get; set; } = string.Empty;
    public string ProcessName { get; set; } = string.Empty;
    public string Purpose { get; set; } = string.Empty;
    public string SelectorJson { get; set; } = "{}";
    public double Confidence { get; set; }
    public int SuccessCount { get; set; }
    public int FailureCount { get; set; }
    public double SuccessRate => SuccessCount + FailureCount == 0 ? 0.5 : SuccessCount * 1.0 / (SuccessCount + FailureCount);
    public DateTime? LastSuccessUtc { get; set; }
    public DateTime? LastFailureUtc { get; set; }
    public DateTime? LastValidatedUtc { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    public UiControlSelector ToUiSelector()
    {
        var s = System.Text.Json.JsonSerializer.Deserialize<UiControlSelector>(SelectorJson) ?? new UiControlSelector();
        s.SelectorId = SelectorId;
        s.ConnectorId = ConnectorId;
        s.Process = ProcessName;
        s.Confidence = Confidence;
        s.LastValidatedUtc = LastValidatedUtc;
        return s;
    }
}

public sealed class InputDetectionResult
{
    public bool Found { get; init; }
    public string StrategyUsed { get; init; } = string.Empty;
    public string? SelectorId { get; init; }
    public string? MatchedName { get; init; }
    public double DurationMs { get; init; }
    public string Message { get; init; } = string.Empty;
}

public sealed class ReadReliabilityDecision
{
    public IReadOnlyList<string> StrategyOrder { get; init; } = [];
    public string BestStrategy { get; init; } = string.Empty;
    public double BestSuccessRate { get; init; }
}

public sealed class ReliabilityDashboardReport
{
    public CapabilityReliabilityScores Capabilities24h { get; init; } = new();
    public CapabilityReliabilityScores Capabilities7d { get; init; } = new();
    public CapabilityReliabilityScores Capabilities30d { get; init; } = new();
    public ReliabilityAuditReport Audit { get; init; } = new();
    public StrategyReliabilityScores StrategyReliability24h { get; init; } = new();
    public Phase96CompletionReport Phase96Completion { get; init; } = new();
    public Phase9ACompletionReport Phase9ACompletion { get; init; } = new();
    public Phase9BCompletionReport Phase9BCompletion { get; init; } = new();
    public Phase9CCompletionReport Phase9CCompletion { get; init; } = new();
    public IReadOnlyList<FailureReasonStat> OcrFailureCauses { get; init; } = [];
    public IReadOnlyList<FailureReasonStat> TopFailureClusters { get; init; } = [];
    public string CertificationStatus { get; init; } = string.Empty;
    public int ConsecutiveHarnessRuns { get; init; }
    public double ConsecutiveHarnessProvenRate { get; init; }
    public IReadOnlyList<FailureReasonStat> TopFailureReasons { get; init; } = [];
    public string Summary { get; init; } = string.Empty;

    [Obsolete("Use Capabilities24h.ReadReliability")]
    public double ReadReliability24h => Capabilities24h.ReadReliability;
    [Obsolete("Use Capabilities24h.InputReliability")]
    public double InputReliability24h => Capabilities24h.InputReliability;
    [Obsolete("Use Capabilities24h.WriteReliability")]
    public double WriteReliability24h => Capabilities24h.WriteReliability;
    [Obsolete("Use Capabilities24h.VerifyReliability")]
    public double VerifyReliability24h => Capabilities24h.VerifyReliability;
    [Obsolete("Use Capabilities7d")]
    public double ReadReliability7d => Capabilities7d.ReadReliability;
    [Obsolete("Use Capabilities7d")]
    public double InputReliability7d => Capabilities7d.InputReliability;
    [Obsolete("Use Capabilities7d")]
    public double WriteReliability7d => Capabilities7d.WriteReliability;
    [Obsolete("Use Capabilities7d")]
    public double VerifyReliability7d => Capabilities7d.VerifyReliability;
    [Obsolete("Use Capabilities30d")]
    public double ReadReliability30d => Capabilities30d.ReadReliability;
    [Obsolete("Use Capabilities30d")]
    public double InputReliability30d => Capabilities30d.InputReliability;
    [Obsolete("Use Capabilities30d")]
    public double WriteReliability30d => Capabilities30d.WriteReliability;
    [Obsolete("Use Capabilities30d")]
    public double VerifyReliability30d => Capabilities30d.VerifyReliability;
    [Obsolete("Use ConsecutiveHarnessProvenRate")]
    public double ConsecutiveHarnessSuccessRate => ConsecutiveHarnessProvenRate;
}

public sealed class FailureReasonStat
{
    public string Reason { get; init; } = string.Empty;
    public int Count { get; init; }
    public double Percentage { get; init; }
}

public sealed class VerificationEvidenceReport
{
    public bool MessageVisible { get; init; }
    public bool InputCleared { get; init; }
    public bool TimestampChanged { get; init; }
    public bool ConversationUpdated { get; init; }
    public bool NotificationObserved { get; init; }
    public int ConfidenceScore { get; init; }
    public bool PassesThreshold => ConfidenceScore >= 70;
}
