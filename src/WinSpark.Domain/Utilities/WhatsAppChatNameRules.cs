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

    // WhatsApp Desktop's raw OS window title becomes "(3) WhatsApp" (or "(99+) WhatsApp")
    // whenever there's an unread badge — this is the app-level title, not a chat name, but
    // it doesn't match the plain "WhatsApp" entry in SidebarNoise above.
    private static readonly Regex UnreadBadgeAppTitleRegex = new(
        @"^\(\d+\+?\)\s*WhatsApp(\s+Desktop)?$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static bool IsSystemOrListViewTitle(string? title)
    {
        if (string.IsNullOrWhiteSpace(title))
            return true;

        var trimmed = title.Trim();
        if (SidebarNoise.Contains(trimmed))
            return true;

        if (UnreadBadgeAppTitleRegex.IsMatch(trimmed))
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

        if (string.Equals(
                CollapseRepeatedLetters(left),
                CollapseRepeatedLetters(right),
                StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var (shorter, longer) = left.Length <= right.Length ? (left, right) : (right, left);
        if (shorter.Length < 4)
            return false;

        if (!longer.StartsWith(shorter, StringComparison.OrdinalIgnoreCase) &&
            !longer.StartsWith(CollapseRepeatedLetters(shorter), StringComparison.OrdinalIgnoreCase) &&
            !CollapseRepeatedLetters(longer).StartsWith(shorter, StringComparison.OrdinalIgnoreCase) &&
            !CollapseRepeatedLetters(longer).StartsWith(CollapseRepeatedLetters(shorter), StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var coverage = (double)shorter.Length / longer.Length;
        if (coverage < 0.65 && longer.Length - shorter.Length > 3)
            return false;

        if (longer.Length > shorter.Length)
        {
            var boundary = longer[shorter.Length];
            var atWordBoundary = boundary is ' ' or '-' or '.' or '…' or '(' or ')';
            if (!atWordBoundary)
            {
                // Mid-word "truncation" is only a plausible OCR/UI-clipping artifact for
                // multi-word labels — WhatsApp's sidebar clips the LAST visible word, it
                // never hands back a single short word cut off partway through. A one-word
                // shorter name ending abruptly (e.g. "Priya" vs "Priyaa") is far more likely
                // to be a genuinely different, complete name than a truncated label.
                if (GetWords(shorter).Length < 2 || coverage < 0.80)
                    return false;
            }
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

    /// <summary>
    /// True when OCR likely read the same contact/chat label with typos (i/l, th/h, mi/mq, etc.).
    /// Used only for verify guards — never for send-to-wrong-chat without additional checks.
    /// </summary>
    public static bool OcrLikelyMatches(string? requested, string? candidate)
    {
        if (ChatNamesMatch(requested, candidate))
            return true;

        if (string.IsNullOrWhiteSpace(requested) || string.IsNullOrWhiteSpace(candidate))
            return false;

        var left = NormalizeName(requested);
        var right = NormalizeName(candidate);
        if (left.Length < 4 || right.Length < 4)
            return false;

        if (DiffersOnlyByDoubledLetters(left, right))
            return false;

        if (NormalizedEditSimilarity(left, right) >= 0.68)
            return true;

        var leftWords = GetWords(left);
        var rightWords = GetWords(right);
        if (leftWords.Length == 0 || rightWords.Length == 0)
            return false;

        if (NormalizedEditSimilarity(leftWords[0], rightWords[0]) >= 0.72)
        {
            if (DiffersOnlyByDoubledLetters(leftWords[0], rightWords[0]))
                return false;

            if (leftWords.Length == 1 && rightWords.Length > 1)
            {
                var coverage = (double)leftWords[0].Length / right.Length;
                if (coverage < 0.65)
                    return false;
            }

            if (rightWords.Length == 1 && leftWords.Length > 1)
            {
                var coverage = (double)rightWords[0].Length / left.Length;
                if (coverage < 0.65)
                    return false;
            }

            if (leftWords.Length == 1 || rightWords.Length == 1)
                return true;

            return NormalizedEditSimilarity(left, right) >= 0.55;
        }

        return false;
    }

    private static bool DiffersOnlyByDoubledLetters(string left, string right) =>
        string.Equals(
            CollapseDoubledLetters(left),
            CollapseDoubledLetters(right),
            StringComparison.OrdinalIgnoreCase);

    private static string CollapseDoubledLetters(string value) =>
        Regex.Replace(value, @"(.)\1+", "$1", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static double NormalizedEditSimilarity(string left, string right)
    {
        if (left.Length == 0 || right.Length == 0)
            return 0;

        var dist = LevenshteinDistance(left, right);
        return 1.0 - dist / (double)Math.Max(left.Length, right.Length);
    }

    private static int LevenshteinDistance(string left, string right)
    {
        var n = left.Length;
        var m = right.Length;
        var d = new int[n + 1, m + 1];

        for (var i = 0; i <= n; i++)
            d[i, 0] = i;
        for (var j = 0; j <= m; j++)
            d[0, j] = j;

        for (var i = 1; i <= n; i++)
        {
            for (var j = 1; j <= m; j++)
            {
                var cost = left[i - 1] == right[j - 1] ? 0 : 1;
                d[i, j] = Math.Min(
                    Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1),
                    d[i - 1, j - 1] + cost);
            }
        }

        return d[n, m];
    }

    private static string NormalizeName(string value)
    {
        var trimmed = StripDecorations(value.Trim().TrimEnd('.', '…', ' '));
        // Treat "NOVUS CLUB - 2.0" and "novus club 2.0" as the same label.
        var collapsed = Regex.Replace(trimmed, @"\s*[-–—]\s*", " ");
        return Regex.Replace(collapsed, @"\s+", " ").Trim();
    }

    /// <summary>Strip emojis and symbols so "Muju 👬" matches typed "Mujju".</summary>
    public static string StripDecorations(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return string.Empty;

        var sb = new System.Text.StringBuilder(value.Length);
        foreach (var c in value)
        {
            if (char.IsLetterOrDigit(c) || c is ' ' or '-' or '.' or '\'' or '(' or ')' or '…')
                sb.Append(c);
        }

        return sb.ToString();
    }

    /// <summary>
    /// Collapse doubled CONSONANTS only: mujju → muju. Vowel doubling is deliberately left
    /// alone — it's a common intentional spelling distinction between different real names
    /// (e.g. "Priya" vs "Priyaa", "Aman" vs "Amaan"), whereas doubled consonants are the more
    /// common OCR/typo artifact this exists to tolerate.
    /// </summary>
    public static string CollapseRepeatedLetters(string value) =>
        Regex.Replace(value, @"([b-df-hj-np-tv-z])\1+", "$1", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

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

    /// <summary>Looser filter for Refresh-chats picker — keeps group/contact titles OCR often misclassifies.</summary>
    public static bool IsPickableChatName(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return false;

        var trimmed = text.Trim();
        if (trimmed.Length < 2 || trimmed.Length > 80)
            return false;
        if (trimmed.StartsWith('~'))
            return false;
        if (SidebarNoise.Contains(trimmed))
            return false;
        if (BadgeRegex.IsMatch(trimmed))
            return false;
        if (TimeRegex.IsMatch(trimmed))
            return false;
        if (trimmed.All(char.IsDigit))
            return false;
        if (trimmed.StartsWith("You:", StringComparison.OrdinalIgnoreCase))
            return false;

        return true;
    }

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
