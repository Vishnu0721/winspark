namespace WinSpark.Domain.Entities;

public sealed class ContextSnapshotEntity
{
    public long Id { get; set; }
    public string SnapshotId { get; set; } = string.Empty;
    public string ContextJson { get; set; } = "{}";
    public string Summary { get; set; } = string.Empty;
    public string ActiveProcessName { get; set; } = string.Empty;
    public DateTime CapturedAtUtc { get; set; }
}
