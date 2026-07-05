namespace WinSpark.Domain.Utilities;

public static class BrowserProcessRules
{
    private static readonly HashSet<string> Supported = new(StringComparer.OrdinalIgnoreCase)
    {
        "chrome",
        "msedge",
        "firefox"
    };

    public static bool IsSupportedBrowser(string? processName)
    {
        var normalized = NormalizeProcessName(processName);
        return normalized is not null && Supported.Contains(normalized);
    }

    public static string ResolveBrowserDisplayName(string? processName)
    {
        if (string.IsNullOrWhiteSpace(processName))
            return "Browser";

        return NormalizeProcessName(processName) switch
        {
            "msedge" => "Edge",
            "firefox" => "Firefox",
            "chrome" => "Chrome",
            _ => "Browser"
        };
    }

    internal static string? NormalizeProcessName(string? processName)
    {
        if (string.IsNullOrWhiteSpace(processName))
            return null;

        var trimmed = processName.Trim();
        if (trimmed.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            trimmed = trimmed[..^4];

        return trimmed;
    }
}
