namespace WinSpark.Domain.Models;

public sealed class WindowIntelligenceResult
{
    public long WindowHandle { get; init; }
    public string WindowTitle { get; init; } = string.Empty;
    public string ProcessName { get; init; } = string.Empty;
    public int ProcessId { get; init; }
    public DateTime AnalyzedAtUtc { get; init; }
    public TimeSpan AnalysisDuration { get; init; }
    public UiControlInfo? RootControl { get; init; }
    public string? ErrorMessage { get; init; }
    public bool IsSuccess => string.IsNullOrEmpty(ErrorMessage);
}
