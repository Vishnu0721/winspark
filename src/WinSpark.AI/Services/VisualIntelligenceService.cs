using System.Text.Json;
using WinSpark.Domain.Interfaces.AI;
using WinSpark.Domain.Models.AI;
using WinSpark.Domain.Models.Connectors;

namespace WinSpark.AI.Services;

public sealed class VisualIntelligenceService : IVisualIntelligenceService
{
    private const double EscalationThreshold = 60;

    private readonly IAIGateway _gateway;

    public VisualIntelligenceService(IAIGateway gateway)
    {
        _gateway = gateway;
    }

    public async Task<WhatsAppConversationContext?> InterpretLowConfidenceAsync(
        string ocrText,
        string windowTitle,
        string? notificationContext,
        double currentConfidence,
        CancellationToken cancellationToken = default)
    {
        if (currentConfidence >= EscalationThreshold || !_gateway.IsEnabled)
            return null;

        if (string.IsNullOrWhiteSpace(ocrText))
            return null;

        var prompt = $"""
            You are interpreting low-confidence OCR output from WhatsApp Desktop.
            Window title: {windowTitle}
            Notification context: {notificationContext ?? "none"}
            OCR text:
            {ocrText}

            Return JSON only with fields: chatName, latestMessage, visibleMessages (array), confidence (0-100).
            Do not invent messages not present in the OCR text.
            """;

        var result = await _gateway.CompleteChatAsync(new ChatCompletionRequest
        {
            Messages =
            [
                new ChatMessage { Role = "system", Content = "Respond with valid JSON only." },
                new ChatMessage { Role = "user", Content = prompt }
            ],
            MaxTokens = 400,
            Temperature = 0.1
        }, cancellationToken).ConfigureAwait(false);

        if (!result.Success || string.IsNullOrWhiteSpace(result.Content))
            return null;

        try
        {
            using var doc = JsonDocument.Parse(ExtractJson(result.Content));
            var root = doc.RootElement;
            var messages = root.TryGetProperty("visibleMessages", out var arr)
                ? arr.EnumerateArray().Select(e => e.GetString() ?? string.Empty).Where(s => s.Length > 0).ToList()
                : new List<string>();

            return new WhatsAppConversationContext
            {
                ChatName = root.TryGetProperty("chatName", out var cn) ? cn.GetString() ?? string.Empty : string.Empty,
                LatestMessage = root.TryGetProperty("latestMessage", out var lm) ? lm.GetString() ?? string.Empty : messages.LastOrDefault() ?? string.Empty,
                VisibleMessages = messages,
                Confidence = root.TryGetProperty("confidence", out var conf) ? conf.GetDouble() : 65,
                Source = "OCR+GPT",
                RawOcrText = ocrText
            };
        }
        catch
        {
            return null;
        }
    }

    private static string ExtractJson(string content)
    {
        var start = content.IndexOf('{');
        var end = content.LastIndexOf('}');
        return start >= 0 && end > start ? content[start..(end + 1)] : content;
    }
}
