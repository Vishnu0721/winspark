using System.Text.Json;
using System.Text.Json.Serialization;
using WinSpark.Domain.Models.Plugins;

namespace WinSpark.PluginSDK.Manifest;

/// <summary>
/// Reads <c>plugin.json</c> manifests from disk.
/// </summary>
public static class PluginManifestReader
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public static PluginManifest? TryReadFromDirectory(string pluginDirectory)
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

    public static PluginManifest? TryReadAdjacentToAssembly(string assemblyPath)
    {
        var directory = Path.GetDirectoryName(assemblyPath);
        return string.IsNullOrEmpty(directory) ? null : TryReadFromDirectory(directory);
    }
}
