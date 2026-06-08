using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using WinSpark.Domain.Enums;
using WinSpark.Domain.Models.AI;

namespace WinSpark.AI.Providers;

public sealed class OpenAIProvider : BaseChatProvider
{
    public const string Id = "openai";

    public OpenAIProvider(HttpClient httpClient, Func<string?> apiKeyResolver, Func<string> baseUrlResolver, Func<string> modelResolver)
        : base(httpClient, apiKeyResolver, baseUrlResolver, modelResolver) { }

    public override string ProviderId => Id;
    public override string ProviderName => "OpenAI";
    public override AIProviderKind Kind => AIProviderKind.OpenAI;

    public override async Task<ChatCompletionResult> CompleteChatAsync(ChatCompletionRequest request, CancellationToken cancellationToken = default)
    {
        var apiKey = ApiKey;
        if (string.IsNullOrWhiteSpace(apiKey))
            return Failure(ProviderId, DefaultModel, "OpenAI API key is not configured.");

        var model = request.Model ?? DefaultModel;
        var messages = new List<object>();
        if (!string.IsNullOrWhiteSpace(request.SystemPrompt))
            messages.Add(new { role = "system", content = request.SystemPrompt });
        foreach (var msg in request.Messages)
            messages.Add(new { role = msg.Role, content = msg.Content });

        var payload = new
        {
            model,
            messages,
            max_tokens = request.MaxTokens ?? 1024,
            temperature = request.Temperature
        };

        using var httpRequest = new HttpRequestMessage(HttpMethod.Post, $"{BaseUrl.TrimEnd('/')}/chat/completions");
        httpRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
        httpRequest.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");

        try
        {
            using var response = await HttpClient.SendAsync(httpRequest, cancellationToken).ConfigureAwait(false);
            var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                return Failure(ProviderId, model, body);

            using var doc = JsonDocument.Parse(body);
            var content = doc.RootElement.GetProperty("choices")[0].GetProperty("message").GetProperty("content").GetString() ?? string.Empty;
            var usage = doc.RootElement.TryGetProperty("usage", out var usageEl) ? usageEl : default;
            var promptTokens = usage.ValueKind != JsonValueKind.Undefined && usage.TryGetProperty("prompt_tokens", out var pt) ? pt.GetInt32() : EstimateTokens(request.Messages.LastOrDefault()?.Content ?? "");
            var completionTokens = usage.ValueKind != JsonValueKind.Undefined && usage.TryGetProperty("completion_tokens", out var ct) ? ct.GetInt32() : EstimateTokens(content);

            return new ChatCompletionResult
            {
                Success = true,
                Content = content,
                ProviderId = ProviderId,
                Model = model,
                PromptTokens = promptTokens,
                CompletionTokens = completionTokens,
                EstimatedCostUsd = (promptTokens * 0.000001m) + (completionTokens * 0.000002m)
            };
        }
        catch (Exception ex)
        {
            return Failure(ProviderId, model, ex.Message);
        }
    }
}
