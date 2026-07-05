namespace WinSpark.Domain.Utilities;

public static class BrowserObservationRules
{
    public static bool IsObservationTarget(string? processName, string? windowTitle)
    {
        if (WhatsAppWindowTitles.IsObservationTarget(processName, windowTitle))
            return false;

        if (BrowserProcessRules.IsSupportedBrowser(processName))
            return true;

        return BrowserTitleRules.LooksLikeBrowserWindowTitle(windowTitle);
    }

    public static string ResolveProcessNameForObservation(string? processName, string? windowTitle)
    {
        if (BrowserProcessRules.IsSupportedBrowser(processName))
            return processName!.Trim();

        if (BrowserTitleRules.TryInferProcessName(windowTitle, out var inferred))
            return inferred;

        return processName?.Trim() ?? string.Empty;
    }
}
