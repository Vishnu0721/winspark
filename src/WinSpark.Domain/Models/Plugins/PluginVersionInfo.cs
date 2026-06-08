namespace WinSpark.Domain.Models.Plugins;

public sealed class PluginVersionInfo
{
    public string Version { get; init; } = "1.0.0";
    public string? MinimumWinSparkVersion { get; init; }
    public string? MaximumWinSparkVersion { get; init; }
    public DateTime? ReleasedAtUtc { get; init; }
    public string? ReleaseNotes { get; init; }
    public bool IsPrerelease { get; init; }
}
