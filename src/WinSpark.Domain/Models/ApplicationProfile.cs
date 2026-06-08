namespace WinSpark.Domain.Models;

public sealed class ApplicationProfile
{
    public string ProcessName { get; init; } = string.Empty;
    public string FriendlyName { get; init; } = string.Empty;
    public string ExecutablePath { get; init; } = string.Empty;
    public Dictionary<string, string> ProcessInformation { get; init; } = new();
    public IReadOnlyList<ControlPatternSummary> DetectedControls { get; init; } = [];
    public IReadOnlyList<string> DetectedPatterns { get; init; } = [];
    public IReadOnlyList<string> SupportedActions { get; init; } = [];
    public IReadOnlyList<string> AutomationCapabilities { get; init; } = [];
    public DateTime ProfiledAtUtc { get; init; }
}

public sealed class ControlPatternSummary
{
    public string ControlType { get; init; } = string.Empty;
    public int Count { get; init; }
    public IReadOnlyList<string> SampleNames { get; init; } = [];
}
