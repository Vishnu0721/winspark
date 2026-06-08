using System.Text;
using System.Text.Json;
using WinSpark.Domain.Enums;
using WinSpark.Domain.Models.AI;

namespace WinSpark.AI.Providers;

public sealed class GeminiProvider : BaseChatProvider
{
    public const string Id = "gemini";

    public GeminiProvider(HttpClient httpClient, Func<string?> apiKeyResolver, Func<string> baseUrlResolver, Func<string> modelResolver)
        : base(httpClient, apiKeyResolver, baseUrlResolver, modelResolver) { }

    public override string ProviderId => Id;
    public override string ProviderName => "Google Gemini";
    public override AIProviderKind Kind => AIProviderKind.Gemini;

    public override async Task<ChatCompletionResult> CompleteChatAsync(ChatCompletionRequest request, CancellationToken cancellationToken = default)
    {
        var apiKey = ApiKey;
        if (string.IsNullOrWhiteSpace(apiKey))
            return Failure(ProviderId, DefaultModel, "Gemini API key is not configured.");

        var model = request.Model ?? DefaultModel;
        var contents = request.Messages.Select(m => new
        {
            role = m.Role == "assistant" ? "model" : "user",
            parts = new[] { new { text = m.Content } }
        }).ToList();

        var payload = new { contents, generationConfig = new { maxOutputTokens = request.MaxTokens ?? 1024, temperature = request.Temperature } };
        var url = $"{BaseUrl.TrimEnd('/')}/models/{model}:generateContent?key={apiKey}";

        using var httpRequest = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json")
        };

        try
        {
            using var response = await HttpClient.SendAsync(httpRequest, cancellationToken).ConfigureAwait(false);
            var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                return Failure(ProviderId, model, body);

            using var doc = JsonDocument.Parse(body);
            var content = doc.RootElement.GetProperty("candidates")[0].GetProperty("content").GetProperty("parts")[0].GetProperty("text").GetString() ?? string.Empty;

            return new ChatCompletionResult
            {
                Success = true,
                Content = content,
                ProviderId = ProviderId,
                Model = model,
                PromptTokens = EstimateTokens(string.Join(" ", request.Messages.Select(m => m.Content))),
                CompletionTokens = EstimateTokens(content),
                EstimatedCostUsd = 0.0001m
            };
        }
        catch (Exception ex)
        {
            return Failure(ProviderId, model, ex.Message);
        }
    }
}
