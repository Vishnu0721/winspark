namespace WinSpark.Domain.Utilities;

/// <summary>
/// Identifies auxiliary WhatsApp Desktop HWND titles that must not be used for OCR or connectors.
/// </summary>
public static class WhatsAppWindowTitles
{
    private static readonly string[] AuxiliaryMarkers =
    [
        "input sink",
        "client input sink",
        "chrome legacy",
        "webview",
        "msctfime",
        "default ime",
        "gdi+ hook",
        "tooltip",
        "notification",
        "windows input experience"
    ];

    public static bool IsAuxiliary(string? title)
    {
        if (string.IsNullOrWhiteSpace(title))
            return false;

        var lower = title.Trim().ToLowerInvariant();
        // Main WhatsApp shell when no chat is focused — must remain visible in discovery.
        if (lower is "whatsapp")
            return false;

        // WebView2-hosted WhatsApp Desktop titles (e.g. "msedgewebview2 - (4) WhatsApp").
        if (lower.Contains("whatsapp") && !lower.Contains("chrome legacy"))
            return false;

        if (lower is "webview" or "chrome legacy window")
            return true;

        return AuxiliaryMarkers.Any(m => lower.Contains(m, StringComparison.Ordinal));
    }

    public static bool IsPreferredChatWindow(string? title) =>
        !IsAuxiliary(title) &&
        !string.IsNullOrWhiteSpace(title) &&
        (title.Contains("WhatsApp", StringComparison.OrdinalIgnoreCase) || title.Length >= 3);

    public static int ScoreChatWindow(string? title)
    {
        if (!IsPreferredChatWindow(title))
            return int.MinValue;

        var score = 0;
        if (title!.Contains("- WhatsApp", StringComparison.OrdinalIgnoreCase))
            score += 100;
        if (title.Contains("WhatsApp", StringComparison.OrdinalIgnoreCase))
            score += 20;
        score += Math.Min(title.Length, 80);
        return score;
    }

    public static bool IsObservationTarget(string? processName, string? windowTitle)
    {
        if (!string.IsNullOrWhiteSpace(processName) &&
            processName.Contains("whatsapp", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return !string.IsNullOrWhiteSpace(windowTitle) &&
               windowTitle.Contains("WhatsApp", StringComparison.OrdinalIgnoreCase) &&
               !IsAuxiliary(windowTitle);
    }
}
