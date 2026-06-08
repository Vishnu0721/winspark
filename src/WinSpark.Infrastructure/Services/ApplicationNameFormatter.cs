using System.Text;
using WinSpark.Domain.Interfaces.Services;

namespace WinSpark.Infrastructure.Services;

public sealed class ApplicationNameFormatter : IApplicationNameFormatter
{
    private static readonly Dictionary<string, string> KnownNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["chrome"] = "Chrome",
        ["msedge"] = "Edge",
        ["firefox"] = "Firefox",
        ["outlook"] = "Outlook",
        ["excel"] = "Excel",
        ["winword"] = "Word",
        ["powerpnt"] = "PowerPoint",
        ["teams"] = "Teams",
        ["whatsapp"] = "WhatsApp",
        ["devenv"] = "Visual Studio",
        ["code"] = "VS Code",
        ["notepad"] = "Notepad",
        ["explorer"] = "File Explorer",
        ["applicationframehost"] = "UWP App",
        ["systemsettings"] = "Settings",
        ["taskmgr"] = "Task Manager",
        ["spotify"] = "Spotify",
        ["slack"] = "Slack",
        ["discord"] = "Discord"
    };

    public string FormatFriendlyName(string processName, string? windowTitle = null)
    {
        if (string.IsNullOrWhiteSpace(processName))
            return "Unknown";

        var baseName = processName;
        if (baseName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            baseName = baseName[..^4];

        if (KnownNames.TryGetValue(baseName, out var known))
            return known;

        return FormatPascalCase(baseName);
    }

    private static string FormatPascalCase(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return "Unknown";

        var parts = name.Split(['_', '-', ' '], StringSplitOptions.RemoveEmptyEntries);
        var builder = new StringBuilder();

        foreach (var part in parts)
        {
            if (part.Length == 0) continue;
            builder.Append(char.ToUpperInvariant(part[0]));
            if (part.Length > 1)
                builder.Append(part[1..].ToLowerInvariant());
            builder.Append(' ');
        }

        return builder.ToString().Trim();
    }
}
