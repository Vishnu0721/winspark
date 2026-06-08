using WinSpark.Domain.Interfaces.Plugins;

namespace WinSpark.Domain.Models.Plugins;

public sealed class PluginRegistrationInfo
{
    public IPlugin Plugin { get; init; } = null!;
    public PluginManifest? Manifest { get; init; }
    public string? AssemblyPath { get; init; }
}
