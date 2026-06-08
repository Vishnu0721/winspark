namespace WinSpark.Domain.Models.Plugins;

public sealed class PluginMetadata
{
    public string Id { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public string Author { get; init; } = string.Empty;
    public string Publisher { get; init; } = string.Empty;
    public string Category { get; init; } = "General";
    public string License { get; init; } = "MIT";
    public string? Website { get; init; }
    public string? SupportEmail { get; init; }
}
