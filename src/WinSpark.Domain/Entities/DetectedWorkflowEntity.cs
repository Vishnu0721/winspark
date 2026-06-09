namespace WinSpark.Domain.Entities;

public sealed class DetectedWorkflowEntity
{
    public long Id { get; set; }
    public string WorkflowId { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string StepsJson { get; set; } = "[]";
    public int OccurrenceCount { get; set; }
    public double Confidence { get; set; }
    public string? SuggestedAutomationJson { get; set; }
    public DateTime LastDetectedAtUtc { get; set; }
    public DateTime FirstDetectedAtUtc { get; set; }
}
