using System.Text.RegularExpressions;

namespace WinSpark.Domain.Utilities;

/// <summary>
/// Shared heuristics for distinguishing WhatsApp contact names from OCR sidebar noise and message previews.
/// </summary>
public static class WhatsAppChatNameRules
{
    private static readonly Regex BadgeRegex = new(@"^\d{1,3}$", RegexOptions.CultureInvariant);
    private static readonly Regex TimeRegex = new(
        @"^(\d{1,2}:\d{2}(\s?[AP]M)?|Yesterday|Today|Monday|Tuesday|Wednesday|Thursday|Friday|Saturday|Sunday|\d{1,2}/\d{1,2}/\d{2,4})$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly HashSet<string> SidebarNoise = new(StringComparer.OrdinalIgnoreCase)
    {
        "WhatsApp", "Search", "Chats", "Updates", "Channels", "Communities", "Calls", "Settings",
        "Archived", "Starred", "All", "Unread", "Groups", "Favourites", "Favorites",
        "Search or start new chat", "Get WhatsApp for Windows",
        "Starred messages", "Starred Messages"
    };

    public static bool IsSystemOrListViewTitle(string? title)
    {
        if (string.IsNullOrWhiteSpace(title))
            return true;

        var trimmed = title.Trim();
        if (SidebarNoise.Contains(trimmed))
            return true;

        var lower = trimmed.ToLowerInvariant();
        return lower.Contains("starred") ||
               lower.Contains("archived") ||
               lower.StartsWith("calls", StringComparison.Ordinal) ||
               lower.StartsWith("settings", StringComparison.Ordinal) ||
               lower.Contains("search results");
    }

    public static bool ChatNamesMatch(string? requested, string? candidate)
    {
        if (string.IsNullOrWhiteSpace(requested) || string.IsNullOrWhiteSpace(candidate))
            return false;

        var left = NormalizeName(requested);
        var right = NormalizeName(candidate);

        if (string.Equals(left, right, StringComparison.OrdinalIgnoreCase))
            return true;

        var (shorter, longer) = left.Length <= right.Length ? (left, right) : (right, left);
        if (shorter.Length < 4)
            return false;

        if (!longer.StartsWith(shorter, StringComparison.OrdinalIgnoreCase))
            return false;

        var coverage = (double)shorter.Length / longer.Length;
        if (coverage < 0.65 && longer.Length - shorter.Length > 3)
            return false;

        if (longer.Length > shorter.Length)
        {
            var boundary = longer[shorter.Length];
            var atWordBoundary = boundary is ' ' or '-' or '.' or '…' or '(' or ')';
            if (!atWordBoundary && coverage < 0.80)
                return false;
        }

        var shorterWords = GetWords(shorter);
        var longerWords = GetWords(longer);
        if (shorterWords.Length >= 2 && longerWords.Length >= 2)
        {
            var matched = 0;
            for (var i = 0; i < Math.Min(shorterWords.Length, longerWords.Length); i++)
            {
                if (!string.Equals(shorterWords[i], longerWords[i], StringComparison.OrdinalIgnoreCase))
                    break;
                matched++;
            }

            if (matched < 2)
                return false;
        }

        return true;
    }

    private static string NormalizeName(string value)
    {
        var trimmed = value.Trim().TrimEnd('.', '…', ' ');
        // Treat "NOVUS CLUB - 2.0" and "novus club 2.0" as the same label.
        var collapsed = Regex.Replace(trimmed, @"\s*[-–—]\s*", " ");
        return Regex.Replace(collapsed, @"\s+", " ").Trim();
    }

    private static string[] GetWords(string value) =>
        value.Split([' ', '-', '–', '—'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static readonly HashSet<string> MessagePreviewNoise = new(StringComparer.OrdinalIgnoreCase)
    {
        "General", "Photo", "Video", "Audio", "Document", "Sticker", "GIF", "Missed", "Ledu",
        "You", "Reply", "Forwarded", "Deleted", "Poll", "Contact", "Location", "Link", "Voice",
        "message", "typing", "online", "last seen"
    };

    private static readonly string[] MessagePreviewPhrases =
    [
        "thank u", "thank you", "thanks", "ok thank", "its ok", "it's ok",
        "work chai", "please ", "sorry ", "hello ", "hi ", "hey ",
        "see you", "good morning", "good night", "on my way", "call me"
    ];

    public static bool IsLikelyChatName(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return false;

        var trimmed = text.Trim();
        if (trimmed.Length < 2 || trimmed.Length > 64)
            return false;
        if (trimmed.StartsWith('~'))
            return false;
        if (SidebarNoise.Contains(trimmed))
            return false;
        if (MessagePreviewNoise.Contains(trimmed))
            return false;
        if (IsLikelyMessagePreview(trimmed))
            return false;
        if (BadgeRegex.IsMatch(trimmed))
            return false;
        if (TimeRegex.IsMatch(trimmed))
            return false;
        if (trimmed.All(char.IsDigit))
            return false;
        // Short lowercase tokens (e.g. "hoo", "ok") are usually message-preview OCR noise.
        if (trimmed.Length <= 4 && trimmed.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length == 1 &&
            trimmed.All(c => char.IsLower(c) || char.IsDigit(c)))
            return false;

        return true;
    }

    public static bool IsLikelyMessagePreview(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return false;

        var trimmed = text.Trim();
        var lower = trimmed.ToLowerInvariant();
        if (MessagePreviewPhrases.Any(p => lower.Contains(p, StringComparison.Ordinal)))
            return true;

        var words = trimmed.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (words.Length >= 3 && char.IsLower(trimmed[0]))
        {
            var capitalized = words.Count(w => w.Length > 0 && char.IsUpper(w[0]));
            if (capitalized <= 1)
                return true;
        }

        if (words.Length >= 2 &&
            lower.StartsWith("its ", StringComparison.Ordinal) &&
            lower.Contains("thank", StringComparison.Ordinal))
        {
            return true;
        }

        return false;
    }
}
