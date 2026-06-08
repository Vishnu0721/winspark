using WinSpark.Domain.Interfaces.Plugins;

namespace WinSpark.PluginSDK.Base;

/// <summary>
/// Base class for application-specific plugins that target one or more process names.
/// </summary>
public abstract class ApplicationPluginBase : PluginBase, IApplicationPlugin
{
    public abstract IReadOnlyList<string> SupportedProcessNames { get; }

    public bool SupportsProcess(string processName)
    {
        if (string.IsNullOrWhiteSpace(processName))
            return false;

        var normalized = processName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            ? processName[..^4]
            : processName;

        return SupportedProcessNames.Any(p =>
            string.Equals(p, normalized, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(p, processName, StringComparison.OrdinalIgnoreCase));
    }
}
