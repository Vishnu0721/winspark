using System.Text.Json;
using WinSpark.Domain.Models.Connectors;

namespace WinSpark.Infrastructure.Services.WhatsApp;

public sealed class FetchWebhookResponseParser
{
    private static readonly string[] MessageFieldNames =
        ["message", "text", "content", "body", "msg"];

    public FetchWebhookParseResult Parse(int statusCode, string? body)
    {
        if (statusCode == 204)
            return FetchWebhookParseResult.Blank("http-204");

        if (string.IsNullOrWhiteSpace(body))
            return FetchWebhookParseResult.Blank("empty-body");

        var trimmed = body.Trim();
        if (trimmed.Length == 0)
            return FetchWebhookParseResult.Blank("whitespace");

        if (trimmed.StartsWith('{') || trimmed.StartsWith('['))
        {
            try
            {
                using var doc = JsonDocument.Parse(trimmed);
                return ParseJson(doc.RootElement);
            }
            catch (JsonException ex)
            {
                return FetchWebhookParseResult.Error($"Invalid JSON: {ex.Message}");
            }
        }

        return FetchWebhookParseResult.WithMessage(trimmed, "plain-text");
    }

    private static FetchWebhookParseResult ParseJson(JsonElement root)
    {
        if (root.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in root.EnumerateArray())
            {
                var fromItem = ExtractFromObject(item, "json-array-item");
                if (fromItem.HasMessage)
                    return fromItem;
            }

            return FetchWebhookParseResult.Blank("json-array-empty");
        }

        if (root.ValueKind != JsonValueKind.Object)
            return FetchWebhookParseResult.Blank("json-non-object");

        var direct = ExtractFromObject(root, "json-root");
        if (direct.HasMessage)
            return direct;

        if (root.TryGetProperty("data", out var data))
        {
            if (data.ValueKind == JsonValueKind.Object)
            {
                var nested = ExtractFromObject(data, "json-data");
                if (nested.HasMessage)
                    return nested;
            }
            else if (data.ValueKind == JsonValueKind.String)
            {
                var text = data.GetString()?.Trim();
                if (!string.IsNullOrWhiteSpace(text))
                    return FetchWebhookParseResult.WithMessage(text, "json-data-string");
            }
        }

        return FetchWebhookParseResult.Blank("json-no-message");
    }

    private static FetchWebhookParseResult ExtractFromObject(JsonElement obj, string strategyPrefix)
    {
        string? externalId = null;
        if (obj.TryGetProperty("id", out var idEl) && idEl.ValueKind == JsonValueKind.String)
            externalId = idEl.GetString();

        foreach (var field in MessageFieldNames)
        {
            if (!obj.TryGetProperty(field, out var value))
                continue;

            var text = ReadTextValue(value);
            if (!string.IsNullOrWhiteSpace(text))
                return FetchWebhookParseResult.WithMessage(text, $"{strategyPrefix}:{field}", externalId);
        }

        return FetchWebhookParseResult.Blank($"{strategyPrefix}:empty-fields");
    }

    private static string? ReadTextValue(JsonElement value) =>
        value.ValueKind switch
        {
            JsonValueKind.String => value.GetString()?.Trim(),
            JsonValueKind.Number => value.GetRawText(),
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            _ => null
        };
}
