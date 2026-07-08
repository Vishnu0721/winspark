using WinSpark.Domain.Enums;

namespace WinSpark.Domain.Utilities;

public static class AppObservationRules
{
    public static bool IsObservationTarget(string? processName, string? windowTitle)
    {
        if (WhatsAppWindowTitles.IsObservationTarget(processName, windowTitle))
            return false;

        if (BrowserObservationRules.IsObservationTarget(processName, windowTitle))
            return false;

        return ResolveKind(processName, windowTitle) != AppObservationKind.None;
    }

    public static AppObservationKind ResolveKind(string? processName, string? windowTitle)
    {
        var process = NormalizeProcessName(processName);

        if (process.Contains("outlook", StringComparison.OrdinalIgnoreCase) ||
            windowTitle?.Contains("Outlook", StringComparison.OrdinalIgnoreCase) == true)
        {
            return AppObservationKind.Outlook;
        }

        if (process.Equals("explorer", StringComparison.OrdinalIgnoreCase) &&
            IsExplorerObservationWindow(windowTitle))
        {
            return AppObservationKind.Explorer;
        }

        if (process is "wps" or "et" or "wpp" ||
            windowTitle?.Contains("WPS Office", StringComparison.OrdinalIgnoreCase) == true)
        {
            return AppObservationKind.Wps;
        }

        if (process.Equals("cursor", StringComparison.OrdinalIgnoreCase) ||
            windowTitle?.EndsWith(" - Cursor", StringComparison.OrdinalIgnoreCase) == true)
        {
            return AppObservationKind.Cursor;
        }

        if (process.Equals("code", StringComparison.OrdinalIgnoreCase) ||
            windowTitle?.Contains("Visual Studio Code", StringComparison.OrdinalIgnoreCase) == true)
        {
            return AppObservationKind.VsCode;
        }

        if (process is "notepad" or "notepad++" ||
            windowTitle?.Contains("Notepad", StringComparison.OrdinalIgnoreCase) == true)
        {
            return AppObservationKind.Notepad;
        }

        return AppObservationKind.None;
    }

    public static string ResolveDisplayName(AppObservationKind kind) =>
        kind switch
        {
            AppObservationKind.Outlook => "Outlook",
            AppObservationKind.Explorer => "File Explorer",
            AppObservationKind.Wps => "WPS Office",
            AppObservationKind.Cursor => "Cursor",
            AppObservationKind.VsCode => "Visual Studio Code",
            AppObservationKind.Notepad => "Notepad",
            _ => "Application"
        };

    private static bool IsExplorerObservationWindow(string? title)
    {
        if (string.IsNullOrWhiteSpace(title))
            return false;

        if (title.Equals("Program Manager", StringComparison.OrdinalIgnoreCase))
            return false;

        return true;
    }

    private static string NormalizeProcessName(string? processName)
    {
        if (string.IsNullOrWhiteSpace(processName))
            return string.Empty;

        var trimmed = processName.Trim();
        return trimmed.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            ? trimmed[..^4]
            : trimmed;
    }
}
