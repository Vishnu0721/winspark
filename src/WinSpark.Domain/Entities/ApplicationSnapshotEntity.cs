using WinSpark.Domain.Enums;

namespace WinSpark.Domain.Entities;

public sealed class ApplicationSnapshotEntity
{
    public long Id { get; set; }
    public long? ApplicationId { get; set; }
    public long WindowHandle { get; set; }
    public string WindowTitle { get; set; } = string.Empty;
    public string ProcessName { get; set; } = string.Empty;
    public int ProcessId { get; set; }
    public long MemoryBytes { get; set; }
    public double CpuPercent { get; set; }
    public WindowStateKind WindowState { get; set; }
    public bool IsActive { get; set; }
    public DateTime CapturedAtUtc { get; set; }
}
