using System.Text.Json;
using WinSpark.Domain.Models.Plugins;

namespace WinSpark.Infrastructure.Services;

public sealed class PluginManifestLoader
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    public PluginManifest? TryReadFromDirectory(string pluginDirectory)
    {
        var manifestPath = Path.Combine(pluginDirectory, "plugin.json");
        if (!File.Exists(manifestPath))
            return null;

        try
        {
            var json = File.ReadAllText(manifestPath);
            return JsonSerializer.Deserialize<PluginManifest>(json, Options);
        }
        catch
        {
            return null;
        }
    }

    public PluginManifest? TryReadAdjacentToAssembly(string assemblyPath)
    {
        var directory = Path.GetDirectoryName(assemblyPath);
        return string.IsNullOrEmpty(directory) ? null : TryReadFromDirectory(directory);
    }
}
