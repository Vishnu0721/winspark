namespace WinSpark.Domain.Models.Plugins;

public sealed class PluginCompatibilityInfo
{
    public string MinimumOsVersion { get; init; } = "10.0.19041";
    public IReadOnlyList<string> SupportedArchitectures { get; init; } = ["x64", "arm64"];
    public string RequiredDotNetVersion { get; init; } = "8.0";
    public IReadOnlyList<string> SupportedProcessNames { get; init; } = [];
    public IReadOnlyList<string> ProvidedCapabilities { get; init; } = [];
}
