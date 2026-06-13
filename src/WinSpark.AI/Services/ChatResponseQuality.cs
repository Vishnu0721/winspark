using WinSpark.Domain.Models.AI;

namespace WinSpark.AI.Services;

internal static class ChatResponseQuality
{
    public static bool IsEchoOrStub(string? content, ChatCompletionRequest request)
    {
        if (string.IsNullOrWhiteSpace(content))
            return true;

        var trimmed = content.Trim();
        if (trimmed.StartsWith("[Local LLM", StringComparison.OrdinalIgnoreCase))
            return true;

        var lastUser = request.Messages.LastOrDefault(m => m.Role == "user")?.Content
                       ?? request.Messages.LastOrDefault()?.Content
                       ?? string.Empty;

        if (string.IsNullOrWhiteSpace(lastUser))
            return false;

        var candidate = ExtractAfterProcessed(trimmed);
        return Normalize(candidate) == Normalize(lastUser);
    }

    private static string ExtractAfterProcessed(string content)
    {
        const string marker = "Processed:";
        var idx = content.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
        if (idx < 0)
            return content;

        return content[(idx + marker.Length)..].Trim();
    }

    private static string Normalize(string text) =>
        new string(text.Where(c => !char.IsPunctuation(c) && !char.IsWhiteSpace(c)).ToArray()).ToLowerInvariant();
}
