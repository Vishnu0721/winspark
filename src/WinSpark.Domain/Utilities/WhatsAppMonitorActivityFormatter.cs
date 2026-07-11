using WinSpark.Domain.Models.Connectors;

namespace WinSpark.Domain.Utilities;

public static class WhatsAppMonitorActivityFormatter
{
    public static WhatsAppMonitorActivityRow FormatRow(WhatsAppMonitorActivityEntry entry)
    {
        var category = entry.Category?.Trim() ?? string.Empty;
        var message = entry.Message?.Trim() ?? string.Empty;
        var chatName = entry.ChatName?.Trim() ?? string.Empty;
        var time = entry.TimestampUtc.ToLocalTime().ToString("HH:mm:ss");
        var channel = string.IsNullOrWhiteSpace(chatName) ? "—" : chatName;
        var (glyph, label, accent) = Classify(category, message);
        var detail = string.IsNullOrWhiteSpace(message) ? category : message;

        return new WhatsAppMonitorActivityRow
        {
            TimeDisplay = time,
            ChannelDisplay = channel,
            KindGlyph = glyph,
            KindLabel = label,
            DetailText = detail,
            AccentColorHex = accent,
            DisplayLine = BuildDisplayLine(time, channel, glyph, label, detail)
        };
    }

    public static string FormatDisplayLine(WhatsAppMonitorActivityEntry entry) =>
        FormatRow(entry).DisplayLine;

    /// <summary>Verify, received message, and send lines — excludes routine poll noise.</summary>
    public static bool IsVerifyOrSendEntry(WhatsAppMonitorActivityEntry entry)
    {
        var category = entry.Category?.Trim().ToLowerInvariant() ?? string.Empty;
        return category is "send" or "message" ||
               category.StartsWith("verify", StringComparison.Ordinal);
    }

    private static string BuildDisplayLine(
        string time,
        string channel,
        string glyph,
        string label,
        string detail) =>
        $"{time}  {channel,-24}  {glyph} {label,-7}  {detail}";

    private static (string Glyph, string Label, string AccentHex) Classify(string category, string message)
    {
        var lowerCategory = category.ToLowerInvariant();
        var lowerMessage = message.ToLowerInvariant();

        if (lowerCategory is "send")
        {
            if (lowerMessage.Contains("fail") || lowerMessage.Contains("error"))
                return ("✗", "SEND", "#F87171");

            if (lowerMessage.Contains("attempt"))
                return ("⟳", "SEND", "#60A5FA");

            if (lowerMessage.Contains("deliver") || lowerMessage.Contains("sent") || lowerMessage.Contains("verified"))
                return ("✓", "SEND", "#4ADE80");

            return ("•", "SEND", "#93C5FD");
        }

        if (lowerCategory is "poll")
        {
            if (lowerMessage.Contains("error") || lowerMessage.Contains("fail") || lowerMessage.Contains("wrong"))
                return ("⚠", "POLL", "#FB923C");

            if (lowerMessage.Contains("no message") || lowerMessage.Contains("empty") || lowerMessage.Contains("blank"))
                return ("○", "POLL", "#64748B");

            return ("○", "POLL", "#94A3B8");
        }

        if (lowerCategory is "message")
            return ("↓", "MSG", "#38BDF8");

        if (lowerCategory.StartsWith("verify", StringComparison.Ordinal))
            return (lowerMessage.Contains("fail") || lowerMessage.Contains("error") ? "✗" : "✓", "VERIFY", "#22D3EE");

        if (lowerCategory is "monitor")
            return ("●", "MONITOR", "#94A3B8");

        if (lowerCategory is "config" or "test" or "chat bind")
            return ("•", upperLabel(category), "#A5B4FC");

        if (string.IsNullOrWhiteSpace(category))
            return ("•", "INFO", "#CBD5E1");

        return ("•", upperLabel(category), "#CBD5E1");
    }

    private static string upperLabel(string category)
    {
        var trimmed = category.Trim();
        return trimmed.Length <= 8
            ? trimmed.ToUpperInvariant()
            : trimmed[..8].ToUpperInvariant();
    }
}
