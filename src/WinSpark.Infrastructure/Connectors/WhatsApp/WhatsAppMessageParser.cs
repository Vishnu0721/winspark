using System.Text.RegularExpressions;
using WinSpark.Domain.Models.Connectors;
using WinSpark.Domain.Utilities;
using WinSpark.Infrastructure.Services.WhatsApp;

namespace WinSpark.Infrastructure.Connectors.WhatsApp;

public static class WhatsAppMessageParser
{
    private static readonly Regex InlineTimestampRegex = new(
        @"\b\d{1,2}:\d{2}(?:\s*(?:am|pm))?\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static ParsedWhatsAppMessages Parse(string text, double ocrConfidence, string? chatNameOverride = null)
    {
        text = WhatsAppOcrTextNormalizer.NormalizeMonolithic(text);
        var lines = text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(l => l.Length > 0)
            .Select(l => WhatsAppOcrQualityHelper.CleanMessageText(l))
            .Where(l => !string.IsNullOrWhiteSpace(l))
            .ToList();

        var timestamps = lines.Where(IsTimestampLine).ToList();
        var senders = lines.Where(IsSenderLine).Select(l => l.TrimEnd(':')).ToList();
        var messages = ExtractMessages(lines);

        var chatName = chatNameOverride ?? ExtractChatNameFromLines(lines);
        var confidence = ComputeConfidence(ocrConfidence, messages, chatName);

        return new ParsedWhatsAppMessages
        {
            ChatName = chatName,
            Messages = messages,
            Senders = senders,
            Timestamps = timestamps,
            Confidence = confidence
        };
    }

    public static string ExtractChatName(string headerText) =>
        headerText.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .FirstOrDefault(l => !l.Contains("WhatsApp", StringComparison.OrdinalIgnoreCase) && l.Length > 1 && l.Length < 60)
        ?? string.Empty;

    private static List<string> ExtractMessages(List<string> lines)
    {
        var messages = new List<string>();
        var buffer = new List<string>();

        foreach (var line in lines)
        {
            if (IsTimestampLine(line) || IsSenderLine(line) || IsReceiptNoise(line))
            {
                FlushBuffer(messages, buffer);
                continue;
            }

            var cleaned = WhatsAppOcrQualityHelper.CleanMessageText(line);
            if (!string.IsNullOrWhiteSpace(cleaned) && WhatsAppUiAutomation.IsMeaningfulMessageContent(cleaned))
                buffer.Add(cleaned);
        }

        FlushBuffer(messages, buffer);
        return messages
            .Where(m => !WhatsAppOcrQualityHelper.IsTimestampOnly(m) && !WhatsAppOcrQualityHelper.IsGarbageMessage(m))
            .TakeLast(15)
            .ToList();
    }

    private static void FlushBuffer(List<string> messages, List<string> buffer)
    {
        if (buffer.Count == 0) return;
        var joined = WhatsAppOcrQualityHelper.CleanMessageText(string.Join(' ', buffer));
        if (!string.IsNullOrWhiteSpace(joined))
            messages.Add(joined);
        buffer.Clear();
    }

    private static bool IsReceiptNoise(string line)
    {
        var trimmed = line.Trim();
        return trimmed.Length <= 4 &&
               trimmed.All(c => c is 'v' or 'V' or '\'' or '/' or '"' or '’');
    }

    private static string ExtractChatNameFromLines(List<string> lines) =>
        lines.FirstOrDefault(l => !IsTimestampLine(l) && !IsSenderLine(l) && l.Length < 50 && !WhatsAppUiAutomation.IsMeaningfulMessageContent(l))
        ?? string.Empty;

    private static bool IsTimestampLine(string line) =>
        WhatsAppOcrQualityHelper.IsTimestampOnly(line) ||
        InlineTimestampRegex.IsMatch(line) && WhatsAppOcrQualityHelper.CleanMessageText(line).Length == 0;

    private static bool IsSenderLine(string line) =>
        line.EndsWith(':') && line.Length < 40 && !line.Contains(' ');

    private static double ComputeConfidence(double ocrConfidence, IReadOnlyList<string> messages, string chatName)
    {
        var bonus = 0.0;
        if (messages.Count > 0) bonus += 8;
        if (!string.IsNullOrWhiteSpace(chatName)) bonus += 5;
        return Math.Clamp(ocrConfidence + bonus, 0, 98);
    }
}
