namespace WinSpark.Domain.Utilities;

/// <summary>
/// Minimum environment checks so winSpark behaves consistently across PCs.
/// </summary>
public static class WinSparkRuntimeRequirements
{
    /// <summary>Windows 10 2004 (May 2020) — matches target framework win10.0.19041.</summary>
    public const int MinimumWindowsBuild = 19041;

    public static bool IsSupportedWindowsVersion()
    {
        if (!OperatingSystem.IsWindows())
            return false;

        var version = Environment.OSVersion.Version;
        if (version.Major > 10)
            return true;

        if (version.Major < 10)
            return false;

        return version.Build >= MinimumWindowsBuild;
    }

    public static string UnsupportedWindowsMessage =>
        "winSpark requires Windows 10 version 2004 (build 19041) or Windows 11 (64-bit).";
}
