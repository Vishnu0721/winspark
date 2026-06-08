namespace WinSpark.Domain.Models.Plugins;

public sealed class PluginManifest
{
    public PluginMetadata Metadata { get; init; } = new();
    public PluginVersionInfo Version { get; init; } = new();
    public PluginCompatibilityInfo Compatibility { get; init; } = new();
    public IReadOnlyList<PluginDependencyInfo> Dependencies { get; init; } = [];
    public string? AssemblyFileName { get; init; }
    public string? EntryTypeName { get; init; }
    public IReadOnlyList<string> Tags { get; init; } = [];
    public string? MarketplaceUrl { get; init; }
    public string? IconUrl { get; init; }
}
