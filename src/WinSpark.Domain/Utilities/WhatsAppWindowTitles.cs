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

    public static int ScoreChatWindow(string? title) =>
        ScoreObservationWindow(null, title);

    public static int ScoreObservationWindow(string? processName, string? title)
    {
        if (!IsObservationTarget(processName, title))
            return int.MinValue;

        var score = 0;
        if (title!.Contains("- WhatsApp", StringComparison.OrdinalIgnoreCase))
            score += 100;
        if (title.Contains("WhatsApp", StringComparison.OrdinalIgnoreCase))
            score += 20;
        score += Math.Min(title.Length, 80);

        if (IsWebViewHostProcess(processName) &&
            title.Contains("WhatsApp", StringComparison.OrdinalIgnoreCase))
        {
            score += 5000;
        }

        if (title.Contains("- WhatsApp", StringComparison.OrdinalIgnoreCase))
            score += 2000;

        if (UnreadBadgeTitlePattern().IsMatch(title))
            score += 1500;

        if (IsGenericShellTitle(processName, title))
            score -= 4000;

        return score;
    }

    public static bool IsGenericShellTitle(string? processName, string? title)
    {
        if (string.IsNullOrWhiteSpace(title))
            return false;

        if (!title.Trim().Equals("WhatsApp", StringComparison.OrdinalIgnoreCase))
            return false;

        return WhatsAppProcessHelper.IsDesktopProcessName(processName) ||
               processName?.Contains("WhatsApp", StringComparison.OrdinalIgnoreCase) == true;
    }

    public static bool IsObservationTarget(string? processName, string? windowTitle)
    {
        if (IsEditorOrIdeProcess(processName))
            return false;

        if (!string.IsNullOrWhiteSpace(windowTitle) && LooksLikeNonWhatsAppWindowTitle(windowTitle))
            return false;

        if (IsWebViewHostProcess(processName) &&
            !string.IsNullOrWhiteSpace(windowTitle) &&
            windowTitle.Contains("WhatsApp", StringComparison.OrdinalIgnoreCase) &&
            !IsAuxiliary(windowTitle))
        {
            return true;
        }

        if (!string.IsNullOrWhiteSpace(processName) &&
            WhatsAppProcessHelper.IsDesktopProcessName(processName))
        {
            return string.IsNullOrWhiteSpace(windowTitle) || !IsAuxiliary(windowTitle);
        }

        return IsLikelyWhatsAppShellTitle(windowTitle);
    }

    private static bool IsEditorOrIdeProcess(string? processName)
    {
        if (string.IsNullOrWhiteSpace(processName))
            return false;

        var baseName = processName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            ? processName[..^4]
            : processName;

        return baseName.Equals("Cursor", StringComparison.OrdinalIgnoreCase) ||
               baseName.Equals("Code", StringComparison.OrdinalIgnoreCase) ||
               baseName.Equals("devenv", StringComparison.OrdinalIgnoreCase) ||
               baseName.Equals("idea64", StringComparison.OrdinalIgnoreCase) ||
               baseName.Equals("notepad++", StringComparison.OrdinalIgnoreCase);
    }

    private static bool LooksLikeNonWhatsAppWindowTitle(string title)
    {
        var trimmed = title.Trim();
        if (trimmed.Contains(".cs", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Contains(".tsx", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Contains(".js", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Contains(".py", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return trimmed.Contains(" - Cursor", StringComparison.OrdinalIgnoreCase) ||
               trimmed.Contains(" - Visual Studio", StringComparison.OrdinalIgnoreCase) ||
               trimmed.Contains(" - winspark", StringComparison.OrdinalIgnoreCase) ||
               trimmed.Contains("winSpark -", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsLikelyWhatsAppShellTitle(string? title)
    {
        if (string.IsNullOrWhiteSpace(title) || IsAuxiliary(title))
            return false;

        var trimmed = title.Trim();
        if (trimmed.Equals("WhatsApp", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Equals("WhatsApp Desktop", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (UnreadBadgeTitlePattern().IsMatch(trimmed))
            return true;

        return trimmed.Contains("- WhatsApp", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// WebView2-hosted WhatsApp Desktop (msedgewebview2) is a valid host when the title references WhatsApp.
    /// </summary>
    public static bool IsWebViewHostProcess(string? processName) =>
        !string.IsNullOrWhiteSpace(processName) &&
        processName.Contains("msedgewebview2", StringComparison.OrdinalIgnoreCase);

    private static System.Text.RegularExpressions.Regex UnreadBadgeTitlePattern() =>
        new(@"\(\d+\)\s*WhatsApp", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);
}
