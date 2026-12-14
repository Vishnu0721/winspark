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
        "webview",
        "latest message",
        "suggested reply",
        "auto queue",
        "capture & draft",
        "capture and draft",
        "send reply",
        "edit reply",
        "send document",
        "add contact",
        "ask meta ai",
        "download whatsapp",
        "ocr-screenchat",
        "captured ",
        " messages via "
    ];

    public static bool LooksLikeWinSparkPanelOcr(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return false;

        var lower = text.ToLowerInvariant();
        var hits = 0;
        if (lower.Contains("latest message", StringComparison.Ordinal))
            hits++;
        if (lower.Contains("suggested reply", StringComparison.Ordinal))
            hits++;
        if (lower.Contains("auto queue", StringComparison.Ordinal))
            hits++;
        if (lower.Contains("capture & draft", StringComparison.Ordinal) ||
            lower.Contains("capture and draft", StringComparison.Ordinal))
            hits++;
        if (lower.Contains("ocr-screenchat", StringComparison.Ordinal))
            hits++;

        return hits >= 2;
    }

    /// <summary>Clipboard/OCR text scraped from the WhatsApp chat list (timestamps, day names).</summary>
    public static bool LooksLikeChatListClipboard(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return false;

        var lines = text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (lines.Length < 4)
            return false;

        var dayNames = 0;
        var timeLines = 0;
        var dateLines = 0;
        var singleDigits = 0;

        foreach (var line in lines)
        {
            if (line.Equals("Chats", StringComparison.OrdinalIgnoreCase) ||
                line.Equals("All", StringComparison.OrdinalIgnoreCase) ||
                line.Equals("Favourites", StringComparison.OrdinalIgnoreCase) ||
                line.Equals("Groups", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (line is "Friday" or "Saturday" or "Sunday" or "Monday" or "Tuesday" or "Wednesday" or "Thursday" or "Yesterday")
                dayNames++;

            if (StandaloneTimeRegex.IsMatch(line) || TimestampRegex.IsMatch(line))
                timeLines++;

            if (Regex.IsMatch(line, @"^\d{1,2}/\d{1,2}/\d{4}$"))
                dateLines++;

            if (line.Length == 1 && char.IsDigit(line[0]))
                singleDigits++;
        }

        return timeLines >= 3 ||
               dayNames >= 2 ||
               dateLines >= 2 ||
               (timeLines >= 1 && dayNames >= 1) ||
               (timeLines >= 2 && singleDigits >= 2);
    }

    public static bool LooksLikeEmptyConversationPanel(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return false;

        if (LooksLikeWhatsAppWelcomeButton(text))
            return true;

        var lower = text.ToLowerInvariant();
        return lower.Contains("send document", StringComparison.Ordinal) ||
               lower.Contains("add contact", StringComparison.Ordinal) ||
               lower.Contains("ask meta ai", StringComparison.Ordinal) ||
               lower.Contains("download whatsapp", StringComparison.Ordinal);
    }

    /// <summary>OCR often splits welcome buttons, e.g. "Send docume nt".</summary>
    public static bool LooksLikeWhatsAppWelcomeButton(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return false;

        var collapsed = Regex.Replace(text.ToLowerInvariant(), @"\s+", string.Empty);
        return collapsed.Contains("senddocument", StringComparison.Ordinal) ||
               collapsed.Contains("addcontact", StringComparison.Ordinal) ||
               collapsed.Contains("askmetaai", StringComparison.Ordinal) ||
               collapsed.Contains("downloadwhatsapp", StringComparison.Ordinal);
    }

    public static bool HasComposePlaceholder(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return false;

        var lower = text.ToLowerInvariant();
        return lower.Contains("type a message", StringComparison.Ordinal) ||
               lower.Contains("type your message", StringComparison.Ordinal);
    }

    /// <summary>True when full-window OCR still shows WhatsApp Desktop chrome (sidebar, compose, etc.).</summary>
    public static bool HasWhatsAppWindowChrome(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return false;

        if (HasComposePlaceholder(text))
            return true;

        var lower = text.ToLowerInvariant();
        return lower.Contains("chats", StringComparison.Ordinal) ||
               lower.Contains("search or start", StringComparison.Ordinal) ||
               lower.Contains("get whatsapp for windows", StringComparison.Ordinal) ||
               (lower.Contains("whatsapp", StringComparison.Ordinal) &&
                (lower.Contains("updates", StringComparison.Ordinal) ||
                 lower.Contains("communities", StringComparison.Ordinal) ||
                 lower.Contains("channels", StringComparison.Ordinal)));
    }

    /// <summary>
    /// True when OCR is from a foreign window (browser tab, IDE) — not when a WhatsApp chat
    /// simply contains links or HTML in message text.
    /// </summary>
    public static bool LooksLikeForeignWindowCapture(string? rawOcr)
    {
        if (string.IsNullOrWhiteSpace(rawOcr))
            return false;

        if (HasWhatsAppWindowChrome(rawOcr))
            return false;

        return WhatsAppChatNameRules.LooksLikeNonChatOcrDump(rawOcr);
    }

    /// <summary>WhatsApp multi-select toolbar ("0 selected", "2 selected") blocking the compose box.</summary>
    public static bool LooksLikeMessageSelectionBar(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return false;

        return Regex.IsMatch(text.Trim(), @"\b\d+\s+selected\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }

    public static bool IsWinSparkUiNoise(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return false;

        if (LooksLikeWinSparkPanelOcr(text))
            return true;

        if (LooksLikeChatListClipboard(text))
            return true;

        var lower = text.ToLowerInvariant();
        return lower.Contains("auto queue", StringComparison.Ordinal) ||
               lower.Contains("enable auto queue", StringComparison.Ordinal) ||
               lower.Contains("suggested reply", StringComparison.Ordinal) ||
               lower.Contains("capture & draft", StringComparison.Ordinal) ||
               lower.Contains("capture and draft", StringComparison.Ordinal) ||
               lower.Contains("send reply", StringComparison.Ordinal) ||
               lower.Contains("edit reply", StringComparison.Ordinal) ||
               lower.Contains("latest message", StringComparison.Ordinal) ||
               lower.Contains("unread chats", StringComparison.Ordinal) ||
               lower.Contains("refresh now", StringComparison.Ordinal);
    }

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

        if (LooksLikeWinSparkPanelOcr(text))
            return true;

        if (LooksLikeEmptyConversationPanel(text) || LooksLikeWhatsAppWelcomeButton(text))
            return true;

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

            var body = PreferFullIncomingBody(orderedThread[i].Text);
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

            var body = PreferFullIncomingBody(orderedThread[i].Text);
            if (IsValidIncomingReplyTarget(body) &&
                !parts.Any(p => p.Equals(body, StringComparison.OrdinalIgnoreCase)))
                parts.Add(body);
        }

        return string.Join("\n", parts);
    }

    /// <summary>
    /// Keep the full contact bubble for Analyze/reply. Only collapse to the last line when OCR
    /// clearly shows a quoted stack (our prior reply + their new line).
    /// </summary>
    public static string PreferFullIncomingBody(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return string.Empty;

        if (LooksLikeQuotedReplyStack(text))
            return ExtractSenderReplyBody(text);

        return CleanMessageText(text);
    }

    private static bool LooksLikeQuotedReplyStack(string text)
    {
        var lines = text
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(l => l.Length > 0)
            .ToList();

        if (lines.Count < 2)
            return false;

        return lines.Any(IsLikelyAssistantReply) || lines.Any(IsLikelyOurOutgoingReply);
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

        if (IsWinSparkUiNoise(detectedBlob))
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

        if (DraftOverlapMatches(expected, haystack) ||
            (!string.IsNullOrWhiteSpace(extracted) && DraftOverlapMatches(expected, extracted)))
            return true;

        var expectedWords = TokenizeDraftWords(expected);
        if (expectedWords.Count == 0)
            return false;

        var normalizedHaystack = NormalizeDraftText(haystack);
        var matchCount = expectedWords.Count(w => normalizedHaystack.Contains(w, StringComparison.Ordinal));
        var required = Math.Max(2, (int)Math.Ceiling(expectedWords.Count * 0.55));
        return matchCount >= required;
    }

    public static bool IsComposeCleared(string? detectedBlob, string sentDraft)
    {
        if (string.IsNullOrWhiteSpace(detectedBlob))
            return true;

        return !DraftTextPresent(detectedBlob, sentDraft);
    }

    public static bool DraftOverlapMatches(string expected, string detected, double minOverlapRatio = 0.62)
    {
        var left = NormalizeDraftText(expected);
        var right = NormalizeDraftText(detected);
        if (left.Length == 0 || right.Length == 0)
            return false;

        if (left.Contains(right, StringComparison.Ordinal) ||
            right.Contains(left, StringComparison.Ordinal))
        {
            var shorter = Math.Min(left.Length, right.Length);
            var longer = Math.Max(left.Length, right.Length);
            return longer == 0 || (double)shorter / longer >= minOverlapRatio;
        }

        var overlap = LongestCommonSubstringLength(left, right);
        var threshold = (int)Math.Ceiling(Math.Min(left.Length, right.Length) * minOverlapRatio);
        return overlap >= threshold;
    }

    internal static string NormalizeDraftText(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return string.Empty;

        var sb = new System.Text.StringBuilder(text.Length);
        foreach (var ch in text.ToLowerInvariant())
        {
            if (char.IsLetterOrDigit(ch) || ch is ' ' or '\'')
                sb.Append(ch);
        }

        return string.Join(' ',
            sb.ToString()
                .Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
    }

    private static List<string> TokenizeDraftWords(string text) =>
        NormalizeDraftText(text)
            .Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(w => w.Length > 2)
            .ToList();

    private static int LongestCommonSubstringLength(string left, string right)
    {
        if (left.Length == 0 || right.Length == 0)
            return 0;

        var best = 0;
        var rows = left.Length + 1;
        var cols = right.Length + 1;
        var dp = new int[rows, cols];

        for (var i = 1; i < rows; i++)
        {
            for (var j = 1; j < cols; j++)
            {
                if (left[i - 1] != right[j - 1])
                    continue;

                dp[i, j] = dp[i - 1, j - 1] + 1;
                if (dp[i, j] > best)
                    best = dp[i, j];
            }
        }

        return best;
    }

    private static bool IsComposeChromeLine(string line)
    {
        if (IsWinSparkUiNoise(line))
            return true;

        var lower = line.ToLowerInvariant();
        return lower.Contains("type a message", StringComparison.Ordinal) ||
               lower.Contains("type your message", StringComparison.Ordinal) ||
               lower is "search" or "chats";
    }

    private static int CountTimestamps(string text) =>
        text.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Count(l => TimestampRegex.IsMatch(l.Trim()));
}
