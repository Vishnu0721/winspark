using System.Text.RegularExpressions;
using WinSpark.Domain.Models;

namespace WinSpark.AI.Agents.Communication;

public static class CommunicationWindowParser
{
    public static WindowInfo? FindActiveWindow(IReadOnlyList<WindowInfo> windows, Func<string, bool> supportsProcess) =>
        windows.FirstOrDefault(w => w.IsActive && supportsProcess(w.ProcessName))
        ?? windows.FirstOrDefault(w => supportsProcess(w.ProcessName));

    public static int ExtractUnreadCount(string title)
    {
        if (string.IsNullOrWhiteSpace(title))
            return 0;

        var patterns = new[]
        {
            @"\((\d+)\s+unread\)",
            @"\((\d+)\s+new(?:\s+messages?)?\)",
            @"\((\d+)\s+messages?\)",
            @"(\d+)\s+unread\b",
            @"\((\d+)\)\s*(?:WhatsApp\b|unread\b|$)",
            @"\((\d+)\)(?:\s*[-–—|]\s*)?(?:WhatsApp\b|$)",
            @"\((\d+)\)\s*$"
        };

        foreach (var pattern in patterns)
        {
            var match = Regex.Match(title, pattern, RegexOptions.IgnoreCase);
            if (match.Success && int.TryParse(match.Groups[1].Value, out var count) && count > 0)
                return count;
        }

        return 0;
    }

    public static bool ContainsMention(string text) =>
        text.Contains("@", StringComparison.Ordinal) ||
        text.Contains("mentioned you", StringComparison.OrdinalIgnoreCase);

    public static bool IsHighPriority(string text) =>
        text.Contains("urgent", StringComparison.OrdinalIgnoreCase) ||
        text.Contains("important", StringComparison.OrdinalIgnoreCase) ||
        text.Contains("asap", StringComparison.OrdinalIgnoreCase) ||
        text.Contains("high priority", StringComparison.OrdinalIgnoreCase);

    public static bool IsMeetingRelated(string text) =>
        text.Contains("meeting", StringComparison.OrdinalIgnoreCase) ||
        text.Contains("calendar", StringComparison.OrdinalIgnoreCase) ||
        text.Contains("standup", StringComparison.OrdinalIgnoreCase) ||
        text.Contains("sync", StringComparison.OrdinalIgnoreCase);

    public static string ExtractConversationTitle(string title, string platformSuffix)
    {
        if (string.IsNullOrWhiteSpace(title))
            return string.Empty;

        var cleaned = title;
        if (!string.IsNullOrEmpty(platformSuffix))
        {
            var idx = cleaned.LastIndexOf(platformSuffix, StringComparison.OrdinalIgnoreCase);
            if (idx > 0)
                cleaned = cleaned[..idx].Trim();
        }

        cleaned = Regex.Replace(cleaned, @"\(\d+.*?\)", "").Trim();
        return cleaned.TrimEnd('-', '|', ' ');
    }
}
