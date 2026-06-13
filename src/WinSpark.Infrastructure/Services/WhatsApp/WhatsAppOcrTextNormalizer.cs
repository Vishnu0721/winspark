using System.Text.RegularExpressions;
using WinSpark.Domain.Models.AI;
using WinSpark.Domain.Models.Vision;
using WinSpark.Domain.Utilities;
using WinSpark.Infrastructure.Connectors.WhatsApp;

namespace WinSpark.Infrastructure.Services.WhatsApp;

/// <summary>
/// WhatsApp WebView OCR often returns one long line — split and extract real chat lines.
/// </summary>
internal static class WhatsAppOcrTextNormalizer
{
    private static readonly Regex InlineTimestampRegex = new(
        @"\b(\d{1,2}:\d{2}(?:\s?(?:AM|PM))?)\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly string[] UiSplitMarkers =
    [
        "Search or start new chat",
        "Type a message",
        "Type your message",
        "end-to-end encrypted",
        "Messages and calls",
        "Click here for contact info",
        "Today",
        "Yesterday"
    ];

    public static string Normalize(OcrExtractionResult ocr)
    {
        if (!string.IsNullOrWhiteSpace(ocr.Text) && ocr.Lines.Count > 1)
        {
            var fromLines = string.Join('\n',
                ocr.Lines
                    .OrderBy(l => l.BoundingBox.Y)
                    .ThenBy(l => l.BoundingBox.X)
                    .Select(l => l.Text.Trim())
                    .Where(t => t.Length > 0));

            if (CountLines(fromLines) > 1)
                return fromLines;
        }

        return NormalizeMonolithic(ocr.Text ?? string.Empty);
    }

    public static string NormalizeMonolithic(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return string.Empty;

        var trimmed = text.Trim();
        var lines = SplitRawLines(trimmed);
        if (lines.Count > 1)
            return string.Join('\n', lines);

        var split = SplitMonolithicLine(trimmed);
        return split.Count == 0 ? trimmed : string.Join('\n', split);
    }

    public static IReadOnlyList<string> ExtractCandidateMessages(string ocrText)
    {
        var normalized = NormalizeMonolithic(ocrText);
        if (string.IsNullOrWhiteSpace(normalized))
            return [];

        return normalized
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(StripYouPrefix)
            .Where(IsCandidateLine)
            .ToList();
    }

    /// <summary>Last incoming (contact/sender) line from OCR — bottom left bubble wins over thread order.</summary>
    public static string? ExtractLatestIncomingMessage(
        string? rawOcrText,
        OcrExtractionResult? ocr = null,
        int messageAreaWidth = 0)
    {
        if (ocr?.Lines.Count > 0 && messageAreaWidth > 0)
        {
            var spatial = PickBottomMostIncomingBubble(ocr, messageAreaWidth);
            if (!string.IsNullOrWhiteSpace(spatial))
                return spatial;
        }

        if (ocr?.Lines.Count > 0)
        {
            var thread = ExtractMessagesFromOcr(ocr, messageAreaWidth);
            var latest = WhatsAppOcrQualityHelper.PickLatestIncomingFromThread(thread);
            if (!string.IsNullOrWhiteSpace(latest))
                return latest;
        }

        var normalized = string.IsNullOrWhiteSpace(rawOcrText)
            ? string.Empty
            : NormalizeMonolithic(rawOcrText);
        var candidates = ExtractCandidateMessages(normalized);
        for (var i = candidates.Count - 1; i >= 0; i--)
        {
            var line = candidates[i];
            if (IsFromUs(line))
                continue;

            var text = WhatsAppOcrQualityHelper.ExtractSenderReplyBody(StripYouPrefix(line));
            if (text.Length < 2 || !WhatsAppOcrQualityHelper.IsValidIncomingReplyTarget(text))
                continue;
            if (!WhatsAppChatMessageFilter.IsLikelyChatMessage(text))
                continue;
            return TruncateMessage(text);
        }

        return ExtractLatestContactMessage(ocr ?? new OcrExtractionResult { Text = rawOcrText ?? string.Empty });
    }

    public static string? ExtractLatestVisibleMessage(string? rawOcrText, OcrExtractionResult? ocr = null) =>
        ExtractLatestIncomingMessage(rawOcrText, ocr);

    public static string? ExtractLatestContactMessage(OcrExtractionResult ocr)
    {
        var candidates = ExtractCandidateMessages(Normalize(ocr));
        for (var i = candidates.Count - 1; i >= 0; i--)
        {
            var line = candidates[i];
            if (IsFromUs(line))
                continue;
            if (!WhatsAppChatMessageFilter.IsLikelyChatMessage(line))
                continue;
            return TruncateMessage(line);
        }

        return ExtractLastSentence(Normalize(ocr));
    }

    public sealed record OcrBubbleDiagnostic(string Text, int BottomY, int AnchorY, int AnchorX);

    public static IReadOnlyList<OcrBubbleDiagnostic> GroupBubblesForDiagnostics(
        IEnumerable<RecognizedTextLine> lines,
        int regionWidth) =>
        OrderBubblesChronologically(GroupOcrLinesIntoBubbles(lines, regionWidth))
            .Select(b => new OcrBubbleDiagnostic(b.Text, b.BottomY, b.Anchor.BoundingBox.Y, b.Anchor.BoundingBox.X))
            .ToList();

    public static List<WhatsAppMessage> ExtractMessagesFromOcr(OcrExtractionResult ocr, int messageAreaWidth = 0)
    {
        var messages = new List<WhatsAppMessage>();

        if (ocr.Lines.Count > 0)
        {
            var regionWidth = messageAreaWidth > 0
                ? messageAreaWidth
                : ocr.Lines.Max(l => l.BoundingBox.X + l.BoundingBox.Width);

            foreach (var bubble in OrderBubblesChronologically(GroupOcrLinesIntoBubbles(ocr.Lines, regionWidth)))
            {
                var rawText = bubble.Text;
                var anchor = bubble.Anchor;
                var text = WhatsAppOcrQualityHelper.ExtractSenderReplyBody(StripYouPrefix(rawText.Trim()));
                var sender = WhatsAppOcrSenderClassifier.ClassifyBubble(rawText, bubble.Lines, anchor, regionWidth);
                if (regionWidth > 0 &&
                    bubble.Lines.Any(l => WhatsAppOcrSenderClassifier.IsOutgoingBubble(l, regionWidth)) &&
                    !bubble.Lines.Any(l => l.BoundingBox.X < regionWidth * 0.12))
                    sender = MessageSender.Us;
                if (WhatsAppOcrQualityHelper.IsLikelyOurOutgoingReply(text) ||
                    WhatsAppOcrQualityHelper.IsLikelyUserTypedOutgoing(text))
                    sender = MessageSender.Us;
                if (text.Length < 2 || IsUiOnlyLine(text) || !WhatsAppOcrQualityHelper.IsValidIncomingReplyTarget(text))
                {
                    if (sender == MessageSender.Us && text.Length >= 2)
                    {
                        messages.Add(new WhatsAppMessage
                        {
                            Text = TruncateMessage(text),
                            Sender = MessageSender.Us,
                            Timestamp = DateTime.Now,
                            IsQuestion = text.Contains('?')
                        });
                    }

                    continue;
                }

                if (!WhatsAppChatMessageFilter.IsLikelyChatMessage(text))
                    continue;

                messages.Add(new WhatsAppMessage
                {
                    Text = TruncateMessage(text),
                    Sender = sender,
                    Timestamp = DateTime.Now,
                    IsQuestion = text.Contains('?')
                });
            }
        }

        if (messages.Count == 0)
        {
            foreach (var raw in ExtractCandidateMessages(Normalize(ocr)))
            {
                var text = WhatsAppOcrQualityHelper.CleanMessageText(raw);
                if (text.Length < 2 || WhatsAppOcrQualityHelper.IsTimestampOnly(text))
                    continue;
                if (!WhatsAppChatMessageFilter.IsLikelyChatMessage(text))
                    continue;

                messages.Add(new WhatsAppMessage
                {
                    Text = TruncateMessage(text),
                    Sender = WhatsAppOcrSenderClassifier.Classify(text),
                    Timestamp = DateTime.Now,
                    IsQuestion = text.Contains('?')
                });
            }
        }

        var latest = ExtractLatestContactMessage(ocr);
        if (messages.Count == 0 && !string.IsNullOrWhiteSpace(latest))
        {
            messages.Add(new WhatsAppMessage
            {
                Text = latest,
                Sender = MessageSender.Contact,
                Timestamp = DateTime.Now,
                IsQuestion = latest.Contains('?')
            });
        }

        return messages;
    }

    private const int MaxBubbleLineGap = 10;

    private sealed record OcrMessageBubble(
        string Text,
        RecognizedTextLine Anchor,
        int BottomY,
        List<RecognizedTextLine> Lines);

    private static List<OcrMessageBubble> GroupOcrLinesIntoBubbles(
        IEnumerable<RecognizedTextLine> lines,
        int regionWidth)
    {
        var ordered = lines
            .Where(l => !string.IsNullOrWhiteSpace(l.Text))
            .OrderBy(l => l.BoundingBox.Y)
            .ThenBy(l => l.BoundingBox.X)
            .ToList();

        if (ordered.Count == 0)
            return [];

        var width = regionWidth > 0
            ? regionWidth
            : ordered.Max(l => l.BoundingBox.X + l.BoundingBox.Width);

        var groups = new List<List<RecognizedTextLine>>();
        List<RecognizedTextLine>? current = null;

        foreach (var line in ordered)
        {
            // A WhatsApp bubble ends with its timestamp (or read-receipt) line — use it as a
            // hard bubble boundary so every text line above the same timestamp is kept together
            // (multi-line messages), while separate bubbles each ending in a timestamp stay apart.
            if (IsBubbleSeparatorLine(line.Text))
            {
                if (current is { Count: > 0 })
                {
                    groups.Add(current);
                    current = null;
                }

                continue;
            }

            if (current is null || current.Count == 0)
            {
                current = [line];
                continue;
            }

            var prev = current[^1];
            var groupLeft = current.Min(l => l.BoundingBox.X);
            var groupBottom = current.Max(l => l.BoundingBox.Y + l.BoundingBox.Height);
            var lineHeight = Math.Max(1, Math.Min(prev.BoundingBox.Height, line.BoundingBox.Height));

            var sameSide = WhatsAppOcrSenderClassifier.IsIncomingBubble(line, width)
                           == WhatsAppOcrSenderClassifier.IsIncomingBubble(current[0], width);

            // OCR splits one visual line into side-by-side fragments ("Yea" + "it's fine for now").
            var sameRow = IsSameRowContinuation(prev, line, width);

            // Next wrapped/paragraph line of the same bubble: same side, left edges aligned,
            // and stacked within roughly one line height (timestamps already delimit bubbles).
            var yGap = line.BoundingBox.Y - groupBottom;
            var alignedLeft = Math.Abs(line.BoundingBox.X - groupLeft) <= width * 0.20;
            var gapLimit = Math.Max(MaxBubbleLineGap, (int)(lineHeight * 1.6));
            var verticalContinuation = sameSide && alignedLeft && yGap >= -4 && yGap <= gapLimit;

            if (sameRow || verticalContinuation)
            {
                current.Add(line);
            }
            else
            {
                groups.Add(current);
                current = [line];
            }
        }

        if (current is { Count: > 0 })
            groups.Add(current);

        return groups
            .Select(g =>
            {
                var orderedGroup = g
                    .OrderBy(l => l.BoundingBox.Y)
                    .ThenBy(l => l.BoundingBox.X)
                    .ToList();
                var text = string.Join(' ', orderedGroup.Select(l => l.Text.Trim()).Where(t => t.Length > 0));
                var anchor = g.MaxBy(l => l.BoundingBox.Width) ?? g[0];
                var bottomY = g.Max(l => l.BoundingBox.Y + l.BoundingBox.Height);
                return new OcrMessageBubble(text, anchor, bottomY, g);
            })
            .Where(b => b.Text.Length > 0)
            .ToList();
    }

    private static bool IsSameRowContinuation(RecognizedTextLine prev, RecognizedTextLine line, int width)
    {
        if (width <= 0)
            return false;

        var prevBox = prev.BoundingBox;
        var box = line.BoundingBox;

        var verticalOverlap = Math.Min(box.Y + box.Height, prevBox.Y + prevBox.Height) - Math.Max(box.Y, prevBox.Y);
        var minHeight = Math.Max(1, Math.Min(box.Height, prevBox.Height));
        if (verticalOverlap < minHeight * 0.5)
            return false;

        var prevRight = prevBox.X + prevBox.Width;
        var horizontalGap = box.X - prevRight;
        if (horizontalGap < -minHeight || horizontalGap > width * 0.12)
            return false;

        return WhatsAppOcrSenderClassifier.IsIncomingBubble(prev, width)
            == WhatsAppOcrSenderClassifier.IsIncomingBubble(line, width);
    }

    private static IEnumerable<OcrMessageBubble> OrderBubblesChronologically(IEnumerable<OcrMessageBubble> bubbles) =>
        bubbles
            .OrderBy(b => b.BottomY)
            .ThenBy(b => b.Anchor.BoundingBox.Y)
            .ThenBy(b => b.Anchor.BoundingBox.X);

    private static string? PickBottomMostIncomingBubble(OcrExtractionResult ocr, int messageAreaWidth)
    {
        var bubbles = OrderBubblesChronologically(
            GroupOcrLinesIntoBubbles(ocr.Lines, messageAreaWidth)).ToList();

        for (var i = bubbles.Count - 1; i >= 0; i--)
        {
            var bubble = bubbles[i];
            if (!WhatsAppOcrSenderClassifier.IsIncomingBubble(bubble.Anchor, messageAreaWidth))
                continue;

            var sender = WhatsAppOcrSenderClassifier.ClassifyBubble(
                bubble.Text, bubble.Lines, bubble.Anchor, messageAreaWidth);
            if (sender != MessageSender.Contact)
                continue;

            var text = WhatsAppOcrQualityHelper.ExtractSenderReplyBody(StripYouPrefix(bubble.Text.Trim()));
            if (text.Length < 2 || !WhatsAppOcrQualityHelper.IsValidIncomingReplyTarget(text))
                continue;
            if (!WhatsAppChatMessageFilter.IsLikelyChatMessage(text))
                continue;

            return TruncateMessage(text);
        }

        return null;
    }

    private static List<string> SplitRawLines(string text) =>
        text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(l => l.Length > 0)
            .ToList();

    private static List<string> SplitMonolithicLine(string line)
    {
        var working = line;
        foreach (var marker in UiSplitMarkers)
        {
            working = working.Replace(marker, $"\n{marker}\n", StringComparison.OrdinalIgnoreCase);
        }

        working = InlineTimestampRegex.Replace(working, m => $"\n{m.Value}\n");
        var parts = working
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(p => p.Length > 0)
            .ToList();

        if (parts.Count <= 1 && line.Length > 60)
        {
            parts = Regex.Split(line, @"(?<=[.!?])\s+")
                .Select(p => p.Trim())
                .Where(p => p.Length >= 3)
                .ToList();
        }

        return CollapseTimestampSeparatedParts(parts.Where(p => !IsUiOnlyLine(p)).ToList());
    }

    private static List<string> CollapseTimestampSeparatedParts(List<string> parts)
    {
        var messages = new List<string>();
        var buffer = new List<string>();

        foreach (var part in parts)
        {
            if (WhatsAppOcrQualityHelper.IsTimestampOnly(part) || IsReceiptNoise(part))
            {
                FlushMessageBuffer(messages, buffer);
                continue;
            }

            var cleaned = WhatsAppOcrQualityHelper.CleanMessageText(part);
            if (!string.IsNullOrWhiteSpace(cleaned))
                buffer.Add(cleaned);
        }

        FlushMessageBuffer(messages, buffer);
        return messages;
    }

    private static void FlushMessageBuffer(List<string> messages, List<string> buffer)
    {
        if (buffer.Count == 0)
            return;

        messages.Add(string.Join(' ', buffer));
        buffer.Clear();
    }

    private static bool IsReceiptNoise(string line)
    {
        var trimmed = line.Trim();
        return trimmed.Length <= 4 &&
               trimmed.All(c => c is 'v' or 'V' or '\'' or '/' or '"' or '’');
    }

    private static bool IsBubbleSeparatorLine(string text)
    {
        if (IsReceiptNoise(text))
            return true;

        if (WhatsAppOcrQualityHelper.IsTimestampOnly(text) ||
            WhatsAppOcrQualityHelper.IsCorruptedOcrTimestamp(text))
            return true;

        var cleaned = WhatsAppOcrQualityHelper.CleanMessageText(text);
        return string.IsNullOrWhiteSpace(cleaned) || WhatsAppOcrQualityHelper.IsTimestampOnly(cleaned);
    }

    private static bool IsCandidateLine(string line)
    {
        if (string.IsNullOrWhiteSpace(line))
            return false;

        var cleaned = WhatsAppOcrQualityHelper.CleanMessageText(StripYouPrefix(line));
        if (cleaned.Length < 2 || WhatsAppOcrQualityHelper.IsTimestampOnly(cleaned))
            return false;

        if (IsUiOnlyLine(cleaned))
            return false;

        return cleaned.Any(char.IsLetter) &&
               WhatsAppUiAutomation.IsMeaningfulMessageContent(cleaned);
    }

    private static bool IsUiOnlyLine(string line)
    {
        var lower = line.Trim().ToLowerInvariant();
        if (lower is "whatsapp" or "search" or "chats" or "send" or "attach")
            return true;

        return lower.Contains("search or start", StringComparison.Ordinal) ||
               lower.Contains("type a message", StringComparison.Ordinal) ||
               lower.Contains("end-to-end encrypted", StringComparison.Ordinal) ||
               lower.Contains("input sink", StringComparison.Ordinal);
    }

    private static bool IsFromUs(string line) =>
        WhatsAppOcrSenderClassifier.IsOutgoingText(line);

    private static string StripYouPrefix(string line) =>
        line.StartsWith("You:", StringComparison.OrdinalIgnoreCase)
            ? line[4..].Trim()
            : line.Trim();

    // WhatsApp messages can be long multi-line/multi-paragraph bubbles. Keep the full text so the
    // sender's complete message reaches the GPT pipeline; only guard against runaway OCR blobs.
    private const int MaxMessageLength = 2000;

    private static string TruncateMessage(string line) =>
        line.Length <= MaxMessageLength ? line.Trim() : line[..MaxMessageLength].Trim() + "...";

    private static string? ExtractLastSentence(string normalized)
    {
        if (string.IsNullOrWhiteSpace(normalized))
            return null;

        var sentences = Regex.Split(normalized, @"(?<=[.!?])\s+")
            .Select(s => s.Trim())
            .Where(s => s.Length >= 8 && s.Any(char.IsLetter))
            .Where(s => !IsUiOnlyLine(s))
            .Where(s => WhatsAppChatMessageFilter.IsLikelyChatMessage(s))
            .ToList();

        return sentences.Count == 0 ? null : TruncateMessage(sentences[^1]);
    }

    private static int CountLines(string text) =>
        text.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length;
}
