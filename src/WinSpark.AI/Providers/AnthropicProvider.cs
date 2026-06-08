using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using WinSpark.Domain.Enums;
using WinSpark.Domain.Models.AI;

namespace WinSpark.AI.Providers;

public sealed class AnthropicProvider : BaseChatProvider
{
    public const string Id = "anthropic";

    public AnthropicProvider(HttpClient httpClient, Func<string?> apiKeyResolver, Func<string> baseUrlResolver, Func<string> modelResolver)
        : base(httpClient, apiKeyResolver, baseUrlResolver, modelResolver) { }

    public override string ProviderId => Id;
    public override string ProviderName => "Anthropic Claude";
    public override AIProviderKind Kind => AIProviderKind.Anthropic;

    public override async Task<ChatCompletionResult> CompleteChatAsync(ChatCompletionRequest request, CancellationToken cancellationToken = default)
    {
        var apiKey = ApiKey;
        if (string.IsNullOrWhiteSpace(apiKey))
            return Failure(ProviderId, DefaultModel, "Anthropic API key is not configured.");

        var model = request.Model ?? DefaultModel;
        var messages = request.Messages.Select(m => new { role = m.Role == "system" ? "user" : m.Role, content = m.Content }).ToList();

        var payload = new
        {
            model,
            max_tokens = request.MaxTokens ?? 1024,
            messages,
            system = request.SystemPrompt
        };

        using var httpRequest = new HttpRequestMessage(HttpMethod.Post, $"{BaseUrl.TrimEnd('/')}/messages");
        httpRequest.Headers.Add("x-api-key", apiKey);
        httpRequest.Headers.Add("anthropic-version", "2023-06-01");
        httpRequest.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");

        try
        {
            using var response = await HttpClient.SendAsync(httpRequest, cancellationToken).ConfigureAwait(false);
            var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                return Failure(ProviderId, model, body);

            using var doc = JsonDocument.Parse(body);
            var content = doc.RootElement.GetProperty("content")[0].GetProperty("text").GetString() ?? string.Empty;
            var inputTokens = doc.RootElement.TryGetProperty("usage", out var usage) && usage.TryGetProperty("input_tokens", out var it) ? it.GetInt32() : 0;
            var outputTokens = usage.ValueKind != JsonValueKind.Undefined && usage.TryGetProperty("output_tokens", out var ot) ? ot.GetInt32() : 0;

            return new ChatCompletionResult
            {
                Success = true,
                Content = content,
                ProviderId = ProviderId,
                Model = model,
                PromptTokens = inputTokens,
                CompletionTokens = outputTokens,
                EstimatedCostUsd = (inputTokens * 0.000003m) + (outputTokens * 0.000015m)
            };
        }
        catch (Exception ex)
        {
            return Failure(ProviderId, model, ex.Message);
        }
    }
}
