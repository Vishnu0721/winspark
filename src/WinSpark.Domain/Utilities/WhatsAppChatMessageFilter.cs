namespace WinSpark.Domain.Utilities;

public static class WhatsAppChatMessageFilter
{
    private static readonly string[] JunkPhrases =
    [
        "non client input sink window",
        "input sink",
        "client input sink",
        "message list",
        "type a message",
        "search or start",
        "search or start new chat",
        "whatsapp web",
        "end-to-end encrypted",
        "chrome legacy window",
        "webview",
        "windows observation",
        "winspark",
        "windows obs"
    ];

    private static readonly HashSet<string> UiLabels = new(StringComparer.OrdinalIgnoreCase)
    {
        "Search", "Chats", "Updates", "Channels", "Communities",
        "Starred", "Settings", "Archived", "WhatsApp", "Chat", "Messages",
        "Minimize", "Maximize", "Close"
    };

    public static bool IsLikelyChatMessage(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return false;

        var trimmed = text.Trim();
        if (trimmed.Length < 2)
            return false;

        if (UiLabels.Contains(trimmed))
            return false;

        var lower = trimmed.ToLowerInvariant();
        if (lower is "whatsapp" or "chat" or "messages")
            return false;

        foreach (var junk in JunkPhrases)
        {
            if (lower.Contains(junk, StringComparison.Ordinal))
                return false;
        }

        if (lower.EndsWith(" window", StringComparison.Ordinal) && trimmed.Split(' ').Length <= 5)
            return false;

        if (WhatsAppOcrQualityHelper.IsGarbageMessage(trimmed))
            return false;

        return true;
    }

    public static List<string> FilterMessages(IEnumerable<string> messages) =>
        messages.Where(IsLikelyChatMessage).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
}
