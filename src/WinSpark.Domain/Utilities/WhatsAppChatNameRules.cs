using System.Text.RegularExpressions;
using WinSpark.Domain.Models.Connectors;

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

    private static readonly Regex SearchPlaceholderRegex = new(
        @"search.*(start|new).*chat|start.*new.*chat",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex WhatsAppChromeRegex = new(
        @"^(?:[\W\d]{0,4}|[A-Za-z]{1,2}\)?)\s*WhatsApp(\s+Desktop)?$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex UrlLikeRegex = new(
        @"https?:/{0,2}|www\.|[a-z0-9-]{2,}\.(?:com|net|org|io|in|edu|cloud|gov)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex HtmlCssJunkRegex = new(
        @"</?[a-z][\w-]*[>\s]|href\s*=|initial-scale|<link|<header",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly string[] SidebarPreviewGlueTokens =
    [
        " Dear ", " Greetings", " https", " http", " You:", " Thank ", " Thanks "
    ];

    /// <summary>
    /// Strips message-preview OCR glued onto a sidebar name (URL, greeting, HTML).
    /// Empty means the row is not a contact title.
    /// </summary>
    public static string SanitizePickableChatName(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return string.Empty;

        var trimmed = text.Trim();
        if (LooksLikeUrlOrMarkupLabel(trimmed))
            return string.Empty;

        var cut = CutSidebarPreviewGlue(trimmed);
        if (string.IsNullOrWhiteSpace(cut) || LooksLikeUrlOrMarkupLabel(cut))
            return string.Empty;

        var words = GetWords(cut);
        if (words.Length == 1 && words[0].Length <= 2)
            return string.Empty;

        return NormalizePickableChatName(cut);
    }

    /// <summary>Looser filter for Refresh-chats picker — keeps group/contact titles OCR often misclassifies.</summary>
    public static bool IsPickableChatName(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return false;

        var raw = text.Trim();
        // Title-case sanitize must not turn lowercase previews ("ok sir") into fake names.
        if (IsLikelyMessagePreview(raw) || IsLikelySidebarPreviewNoise(raw))
            return false;

        var trimmed = SanitizePickableChatName(raw);
        if (string.IsNullOrWhiteSpace(trimmed))
            return false;

        if (trimmed.Length < 2 || trimmed.Length > 80)
            return false;
        if (trimmed.StartsWith('~'))
            return false;
        if (SidebarNoise.Contains(trimmed))
            return false;
        if (IsSystemOrListViewTitle(trimmed))
            return false;
        if (IsSearchPlaceholderLabel(trimmed))
            return false;
        if (IsWhatsAppChromeLabel(trimmed))
            return false;
        if (BadgeRegex.IsMatch(trimmed))
            return false;
        if (TimeRegex.IsMatch(trimmed))
            return false;
        if (trimmed.All(char.IsDigit))
            return false;
        if (trimmed.StartsWith("You:", StringComparison.OrdinalIgnoreCase))
            return false;
        if (IsLikelyMessagePreview(trimmed))
            return false;
        if (IsLikelySidebarPreviewNoise(trimmed))
            return false;
        if (LooksLikeUrlOrMarkupLabel(trimmed))
            return false;

        return true;
    }

    /// <summary>
    /// True when OCR is a webpage/code dump (or a URL row), not a WhatsApp chat title or thread.
    /// </summary>
    public static bool LooksLikeNonChatOcrDump(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return false;

        var trimmed = text.Trim();
        if (HtmlCssJunkRegex.IsMatch(trimmed))
            return true;

        return LooksLikeUrlOrMarkupLabel(trimmed) &&
               !IsLikelyChatName(SanitizePickableChatName(trimmed));
    }

    internal static bool LooksLikeUrlOrMarkupLabel(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return true;

        var trimmed = text.Trim();
        if (HtmlCssJunkRegex.IsMatch(trimmed))
            return true;
        if (UrlLikeRegex.IsMatch(trimmed))
            return true;

        var compact = Regex.Replace(trimmed, @"\s+", string.Empty);
        if (UrlLikeRegex.IsMatch(compact))
            return true;

        // OCR often drops "://" so a hostname still has several dots and no spaces.
        var words = GetWords(trimmed);
        if (words.Length <= 2 && compact.Count(static c => c == '.') >= 2 && compact.Any(char.IsLetter))
            return true;

        return false;
    }

    private static string CutSidebarPreviewGlue(string text)
    {
        var cutAt = text.Length;
        foreach (var token in SidebarPreviewGlueTokens)
        {
            var idx = text.IndexOf(token, StringComparison.OrdinalIgnoreCase);
            if (idx > 0 && idx < cutAt)
                cutAt = idx;
        }

        return text[..cutAt].Trim();
    }

    /// <summary>Best-effort display label for refresh picker (OCR typos only — verify still uses typed name).</summary>
    public static string NormalizePickableChatName(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return string.Empty;

        var trimmed = name.Trim();
        if (trimmed.Length < 4)
            return trimmed;

        // OCR often drops the leading "I" on "Infosys" → "nfosys".
        if (trimmed.Length >= 5 &&
            char.IsLower(trimmed[0]) &&
            trimmed.StartsWith("nf", StringComparison.OrdinalIgnoreCase))
        {
            return "I" + trimmed;
        }

        if (trimmed.Length >= 4 && !trimmed.Any(char.IsUpper) && trimmed.Any(char.IsLetter))
            return char.ToUpperInvariant(trimmed[0]) + trimmed[1..];

        return trimmed;
    }

    /// <summary>
    /// OCR often reads message previews / read-receipt ticks as sidebar rows (e.g. "v' doing").
    /// Refresh-picker only — does not affect verify/send name matching.
    /// </summary>
    public static bool IsLikelySidebarPreviewNoise(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return true;

        var trimmed = text.Trim();
        if (trimmed.Length < 3)
            return true;

        if (trimmed.StartsWith("You:", StringComparison.OrdinalIgnoreCase) ||
            trimmed.StartsWith("You reacted", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        // OCR of ✓✓ / ticks glued to short message text.
        if (SidebarPreviewTickRegex.IsMatch(trimmed))
            return true;

        if (trimmed.Contains('\'', StringComparison.Ordinal) &&
            trimmed.Length < 28 &&
            GetWords(trimmed).Length <= 4)
        {
            return true;
        }

        // Short lowercase sentence fragments are previews, not chat titles.
        if (trimmed.Length < 22 &&
            char.IsLower(trimmed[0]) &&
            GetWords(trimmed).Length <= 4 &&
            !trimmed.Any(c => char.IsUpper(c)))
        {
            return true;
        }

        return false;
    }

    private static readonly Regex SidebarPreviewTickRegex = new(
        @"^(?:[\u2713\u2714✓✔]{1,4}\s*\S|v[''`]\s+\S)",
        RegexOptions.CultureInvariant);

    /// <summary>
    /// True when <paramref name="candidate"/> is an OCR fragment of an already-kept picker row
    /// (e.g. "ntosys" after "Infosys", or truncated prefix match).
    /// </summary>
    public static bool IsRedundantPickerLabel(string candidate, string kept)
    {
        if (string.IsNullOrWhiteSpace(candidate) || string.IsNullOrWhiteSpace(kept))
            return false;

        candidate = candidate.Trim();
        kept = kept.Trim();
        if (string.Equals(candidate, kept, StringComparison.OrdinalIgnoreCase))
            return false;

        if (ChatNamesMatch(kept, candidate))
            return true;

        var (shorter, longer) = candidate.Length <= kept.Length ? (candidate, kept) : (kept, candidate);
        if (shorter.Length >= 4 && longer.Length > shorter.Length)
        {
            if (longer.EndsWith(shorter, StringComparison.OrdinalIgnoreCase))
                return true;

            if (longer.Length - shorter.Length <= 2)
            {
                if (NormalizedEditSimilarity(shorter, longer) >= 0.80)
                    return true;

                var withoutFirst = longer[1..];
                if (withoutFirst.Length >= shorter.Length &&
                    NormalizedEditSimilarity(shorter, withoutFirst) >= 0.72)
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>True when two refresh-picker labels refer to the same sidebar row.</summary>
    public static bool PickerLabelsReferToSameChat(string left, string right)
    {
        if (string.IsNullOrWhiteSpace(left) || string.IsNullOrWhiteSpace(right))
            return false;

        left = left.Trim();
        right = right.Trim();
        if (string.Equals(left, right, StringComparison.OrdinalIgnoreCase))
            return true;

        return ChatNamesMatch(left, right) ||
               IsRedundantPickerLabel(left, right) ||
               IsRedundantPickerLabel(right, left) ||
               TruncatedPickerPrefixMatches(left, right) ||
               SamePickerPrefixWords(left, right);
    }

    /// <summary>Pick the fuller sidebar label when merging refresh-picker rows.</summary>
    public static string PreferLongerPickerLabel(string left, string right)
    {
        left = left.Trim();
        right = right.Trim();
        if (left.Length == 0)
            return right;
        if (right.Length == 0)
            return left;

        if (LooksTruncatedPickerLabel(left) && !LooksTruncatedPickerLabel(right))
            return right;
        if (LooksTruncatedPickerLabel(right) && !LooksTruncatedPickerLabel(left))
            return left;

        if (right.Length > left.Length)
            return right;
        if (left.Length > right.Length)
            return left;

        var leftWords = GetWords(left).Length;
        var rightWords = GetWords(right).Length;
        return rightWords > leftWords ? right : left;
    }

    public static string? FindPickableMergeKey(IEnumerable<string> keys, string chatName)
    {
        foreach (var key in keys)
        {
            if (PickerLabelsReferToSameChat(key, chatName))
                return key;
        }

        return null;
    }

    public static WhatsAppSidebarChatInfo MergePickableChatInfo(
        WhatsAppSidebarChatInfo existing,
        WhatsAppSidebarChatInfo incoming) =>
        new()
        {
            ChatName = PreferLongerPickerLabel(existing.ChatName, incoming.ChatName),
            UnreadCount = Math.Max(existing.UnreadCount, incoming.UnreadCount),
            ClickScreenX = incoming.ClickScreenX > 0 ? incoming.ClickScreenX : existing.ClickScreenX,
            ClickScreenY = incoming.ClickScreenY > 0 ? incoming.ClickScreenY : existing.ClickScreenY
        };

    private static bool LooksTruncatedPickerLabel(string name)
    {
        var trimmed = name.Trim();
        return trimmed.EndsWith("...", StringComparison.Ordinal) ||
               trimmed.EndsWith("…", StringComparison.Ordinal) ||
               trimmed.Contains("…", StringComparison.Ordinal);
    }

    private static bool TruncatedPickerPrefixMatches(string left, string right)
    {
        if (!LooksTruncatedPickerLabel(left) && !LooksTruncatedPickerLabel(right))
            return false;

        var a = NormalizeTruncatedPickerPrefix(left);
        var b = NormalizeTruncatedPickerPrefix(right);
        if (a.Length < 4 || b.Length < 4)
            return false;

        var (shorter, longer) = a.Length <= b.Length ? (a, b) : (b, a);
        if (!longer.StartsWith(shorter, StringComparison.OrdinalIgnoreCase))
            return false;

        return (double)shorter.Length / longer.Length >= 0.55;
    }

    private static string NormalizeTruncatedPickerPrefix(string name)
    {
        var trimmed = name.Trim();
        if (trimmed.EndsWith("...", StringComparison.Ordinal))
            trimmed = trimmed[..^3].TrimEnd();
        if (trimmed.EndsWith("…", StringComparison.Ordinal))
            trimmed = trimmed[..^1].TrimEnd();

        return NormalizeName(trimmed);
    }

    /// <summary>
    /// Refresh-picker only: "KTC JOBS" + "KTC JOBS 2024" are the same row, without relaxing verify matching.
    /// </summary>
    private static bool SamePickerPrefixWords(string left, string right)
    {
        var leftWords = GetWords(NormalizeName(left));
        var rightWords = GetWords(NormalizeName(right));
        if (leftWords.Length < 2 || rightWords.Length < 2)
            return false;

        if (leftWords.Length > rightWords.Length)
            (leftWords, rightWords) = (rightWords, leftWords);

        if (leftWords.Length >= rightWords.Length)
            return false;

        for (var i = 0; i < leftWords.Length; i++)
        {
            if (!string.Equals(leftWords[i], rightWords[i], StringComparison.OrdinalIgnoreCase))
                return false;
        }

        return true;
    }

    private static bool IsSearchPlaceholderLabel(string trimmed)
    {
        var withoutLeadingNoise = Regex.Replace(trimmed, @"^[^A-Za-z]+", string.Empty);
        return SearchPlaceholderRegex.IsMatch(withoutLeadingNoise);
    }

    private static bool IsWhatsAppChromeLabel(string trimmed)
    {
        var stripped = StripDecorations(trimmed);
        if (stripped.Length == 0)
            return false;

        if (UnreadBadgeAppTitleRegex.IsMatch(stripped))
            return true;

        return WhatsAppChromeRegex.IsMatch(stripped);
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
