namespace WinSpark.Domain.Models.Plugins;

public sealed class PluginDependencyInfo
{
    public string Id { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string MinimumVersion { get; init; } = "1.0.0";
    public bool IsOptional { get; init; }
    public string? DownloadUrl { get; init; }
}
