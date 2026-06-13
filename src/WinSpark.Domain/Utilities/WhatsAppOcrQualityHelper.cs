using System.Text.RegularExpressions;
using WinSpark.Domain.Models.AI;

namespace WinSpark.Domain.Utilities;

public static class WhatsAppOcrQualityHelper
{
    private static readonly Regex TimestampRegex = new(
        @"^\d{1,2}:\d{2}(\s?(AM|PM))?$|^\d{1,2}:\d{2}\s",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex StandaloneTimeRegex = new(
        @"^\d{1,2}:\d{2}\s*(?:am|pm)?(?:\s*v'?/?)?\s*$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex InlineTimeRegex = new(
        @"\b\d{1,2}:\d{2}(?:\s*(?:am|pm))?\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex ReadReceiptNoiseRegex = new(
        @"\bv\s*[''']?\s*/+|[''']\s*/+",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex OcrTimeNoiseRegex = new(
        @"^[A-Z0-9]{2,8}\s*(am|pm)\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex CorruptedOcrTimeRegex = new(
        @"^\d{1,2}\s+\d{1,2}:\d{1,2}[a-zA-Z]$|^\d{1,2}:\d{1,2}[a-zA-Z]$|^[a-zA-Z]{4,14}\s+\d\s+\d{3,4}$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // OCR frequently mis-reads WhatsApp bubble timestamps and drops the colon, e.g.
    // "11:48 pm" -> "1 pm" / "1 pnm" / "148 pm". These must still be treated as time noise.
    private static readonly Regex GarbledTimeFullRegex = new(
        @"^\d{1,3}(?::\d{2})?\s*[apn]{1,3}m$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex TrailingGarbledTimeRegex = new(
        @"[\s,]*\b\d{1,3}(?::\d{2})?\s*[apn]{1,3}m\.?\s*$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly string[] AssistantReplyMarkers =
    [
        "could you clarify what you mean",
        "can you clarify what you mean",
        "i'm not sure i understand",
        "i'm not quite sure what you're referring",
        "what do you mean by '",
        "what you mean by '",
        "i'm not quite sure what you mean"
    ];

    private static readonly string[] OurOutgoingReplyMarkers =
    [
        "thanks for asking",
        "how about you",
        "i'm good, thanks",
        "im good, thanks",
        "i am good, thanks",
        "great to hear from you",
        "good to hear from you",
        "hope you're doing well",
        "let me know if you need anything",
        "i'd love to visit",
        "i would love to visit",
        "must-see spots",
        "spots on your list"
    ];

    private static readonly string[] UserTypedOutgoingMarkers =
    [
        "which one do you think is the lie",
        "alright, here we go",
        "do sinle line msgs",
        "one line msg"
    ];

    private static readonly string[] GarbageMarkers =
    [
        "non client input sink",
        "input sink window",
        "client input sink",
        "windows observation",
        "winspark",
        "windows obs",
        "type a message",
        "search or start",
        "chrome legacy",
        "webview"
    ];

    /// <summary>OCR mis-read of WhatsApp timestamps (e.g. "11:32 am" → "7 1:2g").</summary>
    public static bool IsCorruptedOcrTimestamp(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return false;

        var trimmed = text.Trim();
        if (CorruptedOcrTimeRegex.IsMatch(trimmed))
            return true;

        if (trimmed.Length > 20 || !trimmed.Any(char.IsDigit))
            return false;

        var words = trimmed.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var timeLike = words.Count(w => Regex.IsMatch(w, @"^\d+[:.]?\d*[a-zA-Z]?$"));
        return timeLike >= words.Length && words.Length >= 1;
    }

    /// <summary>Prior AI / winSpark clarification replies captured from green bubbles or quotes.</summary>
    public static bool IsLikelyAssistantReply(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return false;

        var lower = text.Trim().ToLowerInvariant();
        foreach (var marker in AssistantReplyMarkers)
        {
            if (lower.Contains(marker, StringComparison.Ordinal))
                return true;
        }

        return lower.StartsWith("hey!", StringComparison.Ordinal) &&
               lower.Contains("clarify", StringComparison.Ordinal);
    }

    /// <summary>Short user-typed outgoing lines from our side of the chat (green bubbles).</summary>
    public static bool IsLikelyUserTypedOutgoing(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return false;

        var trimmed = text.Trim();
        if (trimmed.Length <= 3 && trimmed.All(char.IsDigit))
            return true;

        var lower = trimmed.ToLowerInvariant();
        foreach (var marker in UserTypedOutgoingMarkers)
        {
            if (lower.Contains(marker, StringComparison.Ordinal))
                return true;
        }

        return lower.StartsWith("alright, here we go", StringComparison.Ordinal) &&
               lower.Contains("1)", StringComparison.Ordinal);
    }

    /// <summary>Typical winSpark / GPT courtesy replies in our own (green) bubbles.</summary>
    public static bool IsLikelyOurOutgoingReply(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return false;

        if (IsLikelyAssistantReply(text))
            return true;

        var lower = text.Trim().ToLowerInvariant();
        foreach (var marker in OurOutgoingReplyMarkers)
        {
            if (lower.Contains(marker, StringComparison.Ordinal))
                return true;
        }

        return lower.StartsWith("hey!", StringComparison.Ordinal) &&
               (lower.Contains("how about", StringComparison.Ordinal) ||
                lower.Contains("thanks for", StringComparison.Ordinal));
    }

    /// <summary>True when OCR text is only a WhatsApp time stamp (optionally with read-receipt noise).</summary>
    public static bool IsTimestampOnly(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return true;

        var trimmed = text.Trim();
        if (IsCorruptedOcrTimestamp(trimmed))
            return true;

        if (StandaloneTimeRegex.IsMatch(trimmed) || TimestampRegex.IsMatch(trimmed))
            return true;

        if (GarbledTimeFullRegex.IsMatch(trimmed))
            return true;

        if (OcrTimeNoiseRegex.IsMatch(trimmed))
            return true;

        if (!trimmed.Contains(':'))
            return false;

        var withoutTime = InlineTimeRegex.Replace(trimmed, string.Empty);
        withoutTime = ReadReceiptNoiseRegex.Replace(withoutTime, string.Empty).Trim();
        return withoutTime.Length == 0 ||
               (!withoutTime.Any(char.IsLetter) && withoutTime.All(c => char.IsDigit(c) || char.IsWhiteSpace(c) || c is ':' or '.' or '/'));
    }

    /// <summary>Removes inline timestamps and read-receipt OCR fragments from a message line.</summary>
    public static string CleanMessageText(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return string.Empty;

        var trimmed = text.Trim();
        if (IsTimestampOnly(trimmed))
            return string.Empty;

        var cleaned = ReadReceiptNoiseRegex.Replace(trimmed, " ");
        cleaned = InlineTimeRegex.Replace(cleaned, " ");
        cleaned = Regex.Replace(cleaned, @"\b\d{1,2}\s+\d{1,2}:\d{1,2}[a-zA-Z]\b", " ", RegexOptions.IgnoreCase);
        cleaned = Regex.Replace(cleaned, @"\b\d{1,2}:\d{1,2}[a-zA-Z]\b", " ", RegexOptions.IgnoreCase);
        cleaned = Regex.Replace(cleaned, @"\s+\bam\b(?=\s|$)", " ", RegexOptions.IgnoreCase);
        cleaned = Regex.Replace(cleaned, @"\s*'/\s*$", string.Empty);
        cleaned = TrailingGarbledTimeRegex.Replace(cleaned, string.Empty);
        cleaned = Regex.Replace(cleaned, @"\s{2,}", " ").Trim();

        return IsTimestampOnly(cleaned) ? string.Empty : cleaned;
    }

    /// <summary>From quoted WhatsApp OCR, keep only the sender's new reply line.</summary>
    public static string ExtractSenderReplyBody(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return string.Empty;

        var lines = text
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(l => l.Length > 0)
            .ToList();

        if (lines.Count > 1)
        {
            for (var i = lines.Count - 1; i >= 0; i--)
            {
                var line = CleanMessageText(lines[i]);
                if (IsValidIncomingReplyTarget(line))
                    return line;
            }
        }

        var single = CleanMessageText(text);
        if (IsLikelyAssistantReply(single))
        {
            var tail = Regex.Split(single, @"(?<=[.!?])\s+")
                .Select(s => s.Trim())
                .Where(s => s.Length >= 2)
                .LastOrDefault(s => IsValidIncomingReplyTarget(s) && !IsLikelyAssistantReply(s));

            if (!string.IsNullOrWhiteSpace(tail))
                return tail;
        }

        return single;
    }

    public static bool IsValidIncomingReplyTarget(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return false;

        var cleaned = CleanMessageText(text);
        if (string.IsNullOrWhiteSpace(cleaned))
            return false;

        if (IsLikelyOurOutgoingReply(cleaned) || IsLikelyUserTypedOutgoing(cleaned))
            return false;

        if (IsCorruptedOcrTimestamp(cleaned))
            return false;

        return !IsGarbageMessage(cleaned);
    }

    public static bool IsGarbageMessage(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return true;

        if (IsOcrNoiseFragment(text))
            return true;

        var cleaned = CleanMessageText(text);
        if (string.IsNullOrWhiteSpace(cleaned))
            return true;

        var lower = cleaned.ToLowerInvariant();
        if (cleaned.Length > 4000)
            return true;

        foreach (var marker in GarbageMarkers)
        {
            if (lower.Contains(marker, StringComparison.Ordinal))
                return true;
        }

        if (text.Contains('\n') && CountTimestamps(text) >= 4)
            return true;

        var alpha = cleaned.Count(char.IsLetter);
        return alpha < 2 || alpha < cleaned.Length * 0.35;
    }

    public static bool IsOcrNoiseFragment(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return true;

        var trimmed = text.Trim();
        if (IsTimestampOnly(trimmed) || IsCorruptedOcrTimestamp(trimmed))
            return true;

        if (IsLikelyOurOutgoingReply(trimmed) || IsLikelyUserTypedOutgoing(trimmed))
            return true;

        if (trimmed.Length < 24)
        {
            var symbolCount = trimmed.Count(c => !char.IsLetterOrDigit(c) && !char.IsWhiteSpace(c));
            var letterCount = trimmed.Count(char.IsLetter);
            if (symbolCount >= 2 && letterCount < trimmed.Length * 0.55)
                return true;
        }

        return false;
    }

    public static int ScoreMessageQuality(string? text)
    {
        if (string.IsNullOrWhiteSpace(text) || IsGarbageMessage(text))
            return int.MinValue;

        var trimmed = text.Trim();
        var words = trimmed.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var alphaRatio = trimmed.Count(char.IsLetter) / (double)Math.Max(1, trimmed.Length);
        var score = (int)(words.Length * 12 + trimmed.Length + alphaRatio * 40);

        if (words.Length >= 4)
            score += 20;

        return score;
    }

    /// <summary>
    /// Picks the chronologically last non-garbage message (bottom of chat in OCR order).
    /// Never prefers longer/older messages from the top of the thread.
    /// </summary>
    public static string PickLatestChronologicalMessage(IEnumerable<string?> candidates)
    {
        var list = candidates
            .Where(c => !string.IsNullOrWhiteSpace(c))
            .Select(c => c!.Trim())
            .ToList();

        for (var i = list.Count - 1; i >= 0; i--)
        {
            var cleaned = ExtractSenderReplyBody(list[i]);
            if (IsValidIncomingReplyTarget(cleaned))
                return cleaned;
        }

        return string.Empty;
    }

    public static string PickBestLatestMessage(IEnumerable<string?> candidates) =>
        PickLatestChronologicalMessage(candidates);

    /// <summary>
    /// Reply target = last Contact message in the chronologically ordered thread.
    /// </summary>
    public static string PickLatestIncomingFromThread(IReadOnlyList<WhatsAppMessage> orderedThread) =>
        PickLatestContactMessage(orderedThread);

    /// <summary>
    /// Reply target = latest incoming message from the chat partner (Contact/sender), never our own outgoing text.
    /// </summary>
    public static string ResolveLatestReplyTarget(
        IReadOnlyList<WhatsAppMessage> parsedMessages,
        IEnumerable<string?> textFallback,
        string? rawOcrIncomingLine = null)
    {
        var fromThread = PickLatestIncomingFromThread(parsedMessages);
        if (!string.IsNullOrWhiteSpace(fromThread))
            return fromThread;

        var spatialLatest = ExtractSenderReplyBody(rawOcrIncomingLine);
        if (IsValidIncomingReplyTarget(spatialLatest))
            return spatialLatest;

        return PickLatestChronologicalContact(textFallback);
    }

    /// <summary>
    /// Combines the trailing run of consecutive incoming (Contact) messages — everything the chat
    /// partner sent since our last reply — so a reply addresses the full set, not just the last line.
    /// Returns the messages joined chronologically; falls back to the single latest when no run exists.
    /// </summary>
    public static string CombineLatestContactRun(IReadOnlyList<WhatsAppMessage> orderedThread)
    {
        var lastIndex = -1;
        for (var i = orderedThread.Count - 1; i >= 0; i--)
        {
            if (orderedThread[i].Sender != MessageSender.Contact)
                continue;

            var body = ExtractSenderReplyBody(orderedThread[i].Text);
            if (IsValidIncomingReplyTarget(body))
            {
                lastIndex = i;
                break;
            }
        }

        if (lastIndex < 0)
            return string.Empty;

        var startIndex = lastIndex;
        for (var i = lastIndex - 1; i >= 0; i--)
        {
            if (orderedThread[i].Sender == MessageSender.Us)
                break;

            if (orderedThread[i].Sender == MessageSender.Contact)
                startIndex = i;
        }

        var parts = new List<string>();
        for (var i = startIndex; i <= lastIndex; i++)
        {
            if (orderedThread[i].Sender != MessageSender.Contact)
                continue;

            var body = ExtractSenderReplyBody(orderedThread[i].Text);
            if (IsValidIncomingReplyTarget(body) &&
                !parts.Any(p => p.Equals(body, StringComparison.OrdinalIgnoreCase)))
                parts.Add(body);
        }

        return string.Join("\n", parts);
    }

    public static string PickLatestContactMessage(IReadOnlyList<WhatsAppMessage> parsedMessages)
    {
        for (var i = parsedMessages.Count - 1; i >= 0; i--)
        {
            var message = parsedMessages[i];
            if (message.Sender != MessageSender.Contact)
                continue;

            var cleaned = ExtractSenderReplyBody(message.Text);
            if (!IsValidIncomingReplyTarget(cleaned))
                continue;

            return cleaned;
        }

        return string.Empty;
    }

    private static string PickLatestChronologicalContact(IEnumerable<string?> candidates)
    {
        var list = candidates
            .Where(c => !string.IsNullOrWhiteSpace(c))
            .Select(c => c!.Trim())
            .ToList();

        for (var i = list.Count - 1; i >= 0; i--)
        {
            var cleaned = ExtractSenderReplyBody(list[i]);
            if (IsValidIncomingReplyTarget(cleaned))
                return cleaned;
        }

        return string.Empty;
    }

    public static bool IsInstructionBlock(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return false;

        var numberedSteps = System.Text.RegularExpressions.Regex.Matches(text, @"\b\d+\.\s").Count;
        return numberedSteps >= 2 ||
               (text.Contains("1.", StringComparison.Ordinal) && text.Contains("2.", StringComparison.Ordinal));
    }

    public static string ChooseNewestVisible(string rawBottomLine, string parsedLatest)
    {
        if (string.IsNullOrWhiteSpace(parsedLatest))
            return CleanMessageText(rawBottomLine);

        if (IsInstructionBlock(parsedLatest) && !IsInstructionBlock(rawBottomLine))
            return CleanMessageText(rawBottomLine);

        return parsedLatest;
    }

    /// <summary>Formats raw OCR into one message per line with timestamps stripped (for diagnostics display).</summary>
    public static string FormatOcrMessagesForDisplay(string? rawOcrText)
    {
        if (string.IsNullOrWhiteSpace(rawOcrText))
            return string.Empty;

        var lines = rawOcrText
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .SelectMany(chunk => SplitDisplayChunk(chunk))
            .Select(CleanMessageText)
            .Where(t => !string.IsNullOrWhiteSpace(t) && !IsTimestampOnly(t) && !IsGarbageMessage(t))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        return lines.Count == 0 ? CleanMessageText(rawOcrText) : string.Join('\n', lines);
    }

    private static IEnumerable<string> SplitDisplayChunk(string chunk)
    {
        if (string.IsNullOrWhiteSpace(chunk))
            yield break;

        var parts = InlineTimeRegex.Split(chunk);
        foreach (var part in parts)
        {
            var cleaned = CleanMessageText(part);
            if (!string.IsNullOrWhiteSpace(cleaned))
                yield return cleaned;
        }
    }

    public static string TruncateForDisplay(string? text, int maxLength = 140) =>
        string.IsNullOrWhiteSpace(text)
            ? string.Empty
            : text.Length <= maxLength
                ? text.Trim()
                : text[..maxLength].Trim() + "...";

    public static string ExtractComposeDraftFromOcr(string? ocrText)
    {
        if (string.IsNullOrWhiteSpace(ocrText))
            return string.Empty;

        var lines = ocrText
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(l => l.Length > 0)
            .ToList();

        for (var i = lines.Count - 1; i >= 0; i--)
        {
            var line = lines[i];
            if (IsComposeChromeLine(line))
                continue;

            if (TimestampRegex.IsMatch(line))
                continue;

            return line;
        }

        return string.Empty;
    }

    public static bool DraftTextPresent(string? detectedBlob, string expectedDraft)
    {
        if (string.IsNullOrWhiteSpace(expectedDraft))
            return false;

        var expected = expectedDraft.Trim();
        if (string.IsNullOrWhiteSpace(detectedBlob))
            return false;

        var haystack = detectedBlob;
        if (haystack.Contains(expected, StringComparison.OrdinalIgnoreCase))
            return true;

        var extracted = ExtractComposeDraftFromOcr(haystack);
        if (!string.IsNullOrWhiteSpace(extracted) &&
            extracted.Contains(expected, StringComparison.OrdinalIgnoreCase))
            return true;

        var expectedWords = expected
            .Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(w => w.Length > 2)
            .ToList();

        if (expectedWords.Count == 0)
            return false;

        var matchCount = expectedWords.Count(w =>
            haystack.Contains(w, StringComparison.OrdinalIgnoreCase));

        return matchCount >= Math.Max(2, (int)Math.Ceiling(expectedWords.Count * 0.6));
    }

    public static bool IsComposeCleared(string? detectedBlob, string sentDraft)
    {
        if (string.IsNullOrWhiteSpace(detectedBlob))
            return true;

        return !DraftTextPresent(detectedBlob, sentDraft);
    }

    private static bool IsComposeChromeLine(string line)
    {
        var lower = line.ToLowerInvariant();
        return lower.Contains("type a message", StringComparison.Ordinal) ||
               lower.Contains("type your message", StringComparison.Ordinal) ||
               lower is "search" or "chats";
    }

    private static int CountTimestamps(string text) =>
        text.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Count(l => TimestampRegex.IsMatch(l.Trim()));
}
