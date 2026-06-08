using WinSpark.Domain.Enums;

namespace WinSpark.Domain.Models;

public sealed class WindowInfo
{
    public long Handle { get; init; }
    public string Title { get; init; } = string.Empty;
    public string ProcessName { get; init; } = string.Empty;
    public string FriendlyName { get; init; } = string.Empty;
    public int ProcessId { get; init; }
    public string ExecutablePath { get; init; } = string.Empty;
    public long MemoryBytes { get; init; }
    public double CpuPercent { get; init; }
    public DateTime? StartTimeUtc { get; init; }
    public WindowStateKind WindowState { get; init; }
    public bool IsActive { get; init; }

    public string MemoryDisplay => FormatBytes(MemoryBytes);

    public static string FormatBytes(long bytes)
    {
        if (bytes < 1024) return $"{bytes} B";
        if (bytes < 1024 * 1024) return $"{bytes / 1024.0:F1} KB";
        if (bytes < 1024L * 1024 * 1024) return $"{bytes / (1024.0 * 1024):F1} MB";
        return $"{bytes / (1024.0 * 1024 * 1024):F1} GB";
    }
}
