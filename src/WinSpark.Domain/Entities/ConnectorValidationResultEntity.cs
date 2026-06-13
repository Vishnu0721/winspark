namespace WinSpark.Domain.Entities;

public sealed class ConnectorValidationResultEntity
{
    public long Id { get; set; }
    public string ResultId { get; set; } = Guid.NewGuid().ToString("N");
    public string ConnectorId { get; set; } = string.Empty;
    public string TestName { get; set; } = string.Empty;
    public bool Success { get; set; }
    public string? FailureReason { get; set; }
    public double ExecutionTimeMs { get; set; }
    public string StepStatus { get; set; } = "Pass";
    public string? SelectorUsed { get; set; }
    public string? StrategyUsed { get; set; }
    public string? RunId { get; set; }
    public string? EvidenceJson { get; set; }
    public bool ProvenSuccess { get; set; }
    public bool ClaimedSuccess { get; set; }
    public DateTime RanAtUtc { get; set; } = DateTime.UtcNow;
}

public sealed class ConnectorSelectorEntity
{
    public long Id { get; set; }
    public string SelectorId { get; set; } = Guid.NewGuid().ToString("N");
    public string ConnectorId { get; set; } = string.Empty;
    public string ProcessName { get; set; } = string.Empty;
    public string Purpose { get; set; } = string.Empty;
    public string SelectorJson { get; set; } = "{}";
    public double Confidence { get; set; }
    public int SuccessCount { get; set; }
    public int FailureCount { get; set; }
    public DateTime? LastSuccessUtc { get; set; }
    public DateTime? LastFailureUtc { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime? LastValidatedUtc { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}
