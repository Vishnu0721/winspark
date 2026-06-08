namespace WinSpark.Domain.Entities;

public sealed class ApplicationProfileEntity
{
    public long Id { get; set; }
    public string ProcessName { get; set; } = string.Empty;
    public string FriendlyName { get; set; } = string.Empty;
    public string ExecutablePath { get; set; } = string.Empty;
    public string ProcessInformationJson { get; set; } = "{}";
    public string DetectedControlsJson { get; set; } = "[]";
    public string DetectedPatternsJson { get; set; } = "[]";
    public string SupportedActionsJson { get; set; } = "[]";
    public string AutomationCapabilitiesJson { get; set; } = "[]";
    public DateTime ProfiledAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
}
