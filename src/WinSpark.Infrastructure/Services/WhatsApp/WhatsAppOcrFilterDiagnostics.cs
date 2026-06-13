using System.Text.RegularExpressions;
using WinSpark.Domain.Models.AI;
using WinSpark.Domain.Models.Vision;
using WinSpark.Domain.Utilities;
using WinSpark.Infrastructure.Connectors.WhatsApp;

namespace WinSpark.Infrastructure.Services.WhatsApp;

internal static class WhatsAppOcrFilterDiagnostics
{
    private static readonly Regex TimestampLineRegex = new(
        @"^\d{1,2}:\d{2}(\s?(AM|PM))?$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly string[] UiChromePatterns =
    [
        "reply", "forward", "star", "delete", "copy message",
        "today", "yesterday", "online", "typing...",
        "end-to-end encrypted", "messages and calls",
        "search", "attach", "emoji", "send",
        "search or start", "type a message", "type your message"
    ];

    public sealed record ParseDiagnosticResult(
        List<WhatsAppMessage> Messages,
        List<WhatsAppOcrLineDiagnostic> LineDiagnostics,
        string RawOcrText,
        IReadOnlyList<string> First100Lines);

    public static ParseDiagnosticResult ParseWithDiagnostics(string ocrText)
    {
        ocrText = WhatsAppOcrTextNormalizer.NormalizeMonolithic(ocrText);

        var rawLines = ocrText
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(l => l.Trim())
            .Where(l => l.Length > 0)
            .ToList();

        var first100 = rawLines.Take(100).ToList();
        var lineDiagnostics = new List<WhatsAppOcrLineDiagnostic>();
        var messages = new List<WhatsAppMessage>();

        var parsed = WhatsAppMessageParser.Parse(ocrText, 75);
        if (parsed.Messages.Count > 0)
        {
            foreach (var line in rawLines)
            {
                var reason = ClassifyRejection(line);
                var accepted = parsed.Messages.Any(m =>
                    m.Equals(line, StringComparison.OrdinalIgnoreCase) ||
                    m.Contains(line, StringComparison.OrdinalIgnoreCase));

                if (reason is not null && !accepted)
                {
                    lineDiagnostics.Add(new WhatsAppOcrLineDiagnostic
                    {
                        Line = line,
                        Accepted = false,
                        RejectionReason = reason
                    });
                    continue;
                }

                if (parsed.Messages.Contains(line, StringComparer.OrdinalIgnoreCase) ||
                    parsed.Messages.Any(m => m.Contains(line, StringComparison.Ordinal)))
                {
                    lineDiagnostics.Add(new WhatsAppOcrLineDiagnostic { Line = line, Accepted = true });
                }
                else if (reason is not null)
                {
                    lineDiagnostics.Add(new WhatsAppOcrLineDiagnostic
                    {
                        Line = line,
                        Accepted = false,
                        RejectionReason = reason
                    });
                }
                else
                {
                    lineDiagnostics.Add(new WhatsAppOcrLineDiagnostic
                    {
                        Line = line,
                        Accepted = false,
                        RejectionReason = "not classified as message"
                    });
                }
            }

            foreach (var text in parsed.Messages)
            {
                if (!WhatsAppChatMessageFilter.IsLikelyChatMessage(text))
                {
                    lineDiagnostics.Add(new WhatsAppOcrLineDiagnostic
                    {
                        Line = text,
                        Accepted = false,
                        RejectionReason = "chat filter rejected parsed message"
                    });
                    continue;
                }

                messages.Add(new WhatsAppMessage
                {
                    Text = text,
                    Sender = ClassifySender(text),
                    Timestamp = DateTime.Now,
                    IsQuestion = IsQuestionText(text)
                });
            }

            return new ParseDiagnosticResult(messages, lineDiagnostics, ocrText, first100);
        }

        foreach (var line in rawLines)
        {
            var reason = ClassifyRejection(line);
            if (reason is not null)
            {
                lineDiagnostics.Add(new WhatsAppOcrLineDiagnostic
                {
                    Line = line,
                    Accepted = false,
                    RejectionReason = reason
                });
                continue;
            }

            var cleanText = line.StartsWith("You:", StringComparison.OrdinalIgnoreCase)
                ? line[4..].Trim()
                : line;

            if (!WhatsAppChatMessageFilter.IsLikelyChatMessage(cleanText))
            {
                lineDiagnostics.Add(new WhatsAppOcrLineDiagnostic
                {
                    Line = line,
                    Accepted = false,
                    RejectionReason = "chat filter"
                });
                continue;
            }

            lineDiagnostics.Add(new WhatsAppOcrLineDiagnostic { Line = cleanText, Accepted = true });
            messages.Add(new WhatsAppMessage
            {
                Text = cleanText,
                Sender = ClassifySender(line),
                Timestamp = DateTime.Now,
                IsQuestion = IsQuestionText(cleanText)
            });
        }

        return new ParseDiagnosticResult(messages, lineDiagnostics, ocrText, first100);
    }

    private static string? ClassifyRejection(string line)
    {
        if (string.IsNullOrWhiteSpace(line))
            return "empty";

        if (line.Length < 4)
            return "too short";

        var lower = line.ToLowerInvariant();
        if (UiChromePatterns.Any(p => lower == p || lower.StartsWith(p + " ", StringComparison.Ordinal)))
            return "ui label";

        if (WhatsAppOcrQualityHelper.IsTimestampOnly(line) || TimestampLineRegex.IsMatch(line))
            return "timestamp";

        if (!WhatsAppUiAutomation.IsMeaningfulMessageContent(line) &&
            !line.Any(char.IsLetter))
            return "no letters";

        return null;
    }

    private static MessageSender ClassifySender(string line) =>
        WhatsAppOcrSenderClassifier.Classify(line);

    private static bool IsQuestionText(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return false;

        var lower = text.Trim().ToLowerInvariant();
        return text.Contains('?') ||
               lower.StartsWith("when ", StringComparison.Ordinal) ||
               lower.StartsWith("can you", StringComparison.Ordinal);
    }

    /// <summary>
    /// Fallback when strict parsing rejects all lines — keeps likely chat lines from raw OCR.
    /// </summary>
    public static List<WhatsAppMessage> ExtractRelaxedMessages(string ocrText)
    {
        var synthetic = new OcrExtractionResult { Success = true, Text = ocrText, Confidence = 50 };
        var fromNormalizer = WhatsAppOcrTextNormalizer.ExtractMessagesFromOcr(synthetic);
        if (fromNormalizer.Count > 0)
            return fromNormalizer;

        var messages = new List<WhatsAppMessage>();
        ocrText = WhatsAppOcrTextNormalizer.NormalizeMonolithic(ocrText);
        if (string.IsNullOrWhiteSpace(ocrText))
            return messages;

        var rawLines = ocrText
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(l => l.Trim())
            .Where(l => l.Length > 0)
            .ToList();

        foreach (var line in rawLines)
        {
            if (ClassifyRejection(line) is not null)
                continue;

            var cleanText = WhatsAppOcrQualityHelper.CleanMessageText(
                line.StartsWith("You:", StringComparison.OrdinalIgnoreCase)
                    ? line[4..].Trim()
                    : line);

            if (cleanText.Length < 2 || !cleanText.Any(char.IsLetter) || WhatsAppOcrQualityHelper.IsTimestampOnly(cleanText))
                continue;

            if (!WhatsAppChatMessageFilter.IsLikelyChatMessage(cleanText))
                continue;

            messages.Add(new WhatsAppMessage
            {
                Text = cleanText,
                Sender = ClassifySender(line),
                Timestamp = DateTime.Now,
                IsQuestion = IsQuestionText(cleanText)
            });
        }

        if (messages.Count == 0)
        {
            var lastMeaningful = rawLines
                .Select(l => WhatsAppOcrQualityHelper.CleanMessageText(
                    l.StartsWith("You:", StringComparison.OrdinalIgnoreCase) ? l[4..].Trim() : l))
                .LastOrDefault(l => l.Length >= 2 && l.Any(char.IsLetter) && !WhatsAppOcrQualityHelper.IsTimestampOnly(l));

            if (!string.IsNullOrWhiteSpace(lastMeaningful) &&
                !WhatsAppOcrQualityHelper.IsGarbageMessage(lastMeaningful))
            {
                messages.Add(new WhatsAppMessage
                {
                    Text = lastMeaningful,
                    Sender = MessageSender.Contact,
                    Timestamp = DateTime.Now,
                    IsQuestion = IsQuestionText(lastMeaningful)
                });
            }
        }

        return messages;
    }
}
