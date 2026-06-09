namespace WinSpark.Domain.Entities;

public sealed class WorkflowPatternEntity
{
    public long Id { get; set; }
    public string PatternKey { get; set; } = string.Empty;
    public string ProcessName { get; set; } = string.Empty;
    public string? WindowTitle { get; set; }
    public int SequenceIndex { get; set; }
    public DateTime OccurredAtUtc { get; set; }
}
