using System.Text.Json;
using WinSpark.AI.Providers;
using WinSpark.Domain.Interfaces.AI;
using WinSpark.Domain.Interfaces.Repositories;
using WinSpark.Domain.Models.AI;

namespace WinSpark.AI.Services.Conversation;

internal static class ConversationGptHelper
{
    public static async Task<string?> CompleteJsonAsync(
        IAIGateway gateway,
        ISettingsRepository settings,
        string systemPrompt,
        string userPrompt,
        int maxTokens,
        CancellationToken cancellationToken)
    {
        if (!gateway.IsEnabled)
            return null;

        var model = await settings.GetValueAsync(Domain.Constants.WinSparkConstants.SettingsAiDefaultModel, cancellationToken)
            .ConfigureAwait(false);

        var result = await gateway.CompleteChatAsync(new ChatCompletionRequest
        {
            SystemPrompt = systemPrompt,
            Messages = [new ChatMessage { Role = "user", Content = userPrompt }],
            MaxTokens = maxTokens,
            Temperature = 0.3,
            Model = GPT55TurboProvider.NormalizeModelName(string.IsNullOrWhiteSpace(model) ? null : model)
        }, cancellationToken).ConfigureAwait(false);

        return result.Success ? result.Content : null;
    }

    public static string ExtractJson(string content)
    {
        var start = content.IndexOf('{');
        var end = content.LastIndexOf('}');
        return start >= 0 && end > start ? content[start..(end + 1)] : content;
    }

    public static string ExtractJsonArray(string content)
    {
        var start = content.IndexOf('[');
        var end = content.LastIndexOf(']');
        return start >= 0 && end > start ? content[start..(end + 1)] : "[]";
    }

    public static JsonElement? TryParseObject(string? content)
    {
        if (string.IsNullOrWhiteSpace(content))
            return null;
        try
        {
            using var doc = JsonDocument.Parse(ExtractJson(content));
            return doc.RootElement.Clone();
        }
        catch
        {
            return null;
        }
    }

    public static double ReadDouble(JsonElement element, double fallback = 0)
    {
        if (element.ValueKind == JsonValueKind.Number && element.TryGetDouble(out var number))
            return number;

        if (element.ValueKind == JsonValueKind.String &&
            double.TryParse(element.GetString(), out var parsed))
            return parsed;

        return fallback;
    }

    public static bool ReadBoolean(JsonElement element, bool fallback = false)
    {
        if (element.ValueKind == JsonValueKind.True)
            return true;
        if (element.ValueKind == JsonValueKind.False)
            return false;

        if (element.ValueKind == JsonValueKind.String &&
            bool.TryParse(element.GetString(), out var parsed))
            return parsed;

        return fallback;
    }
}
