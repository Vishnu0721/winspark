using System.Text;
using System.Text.Json;
using WinSpark.Domain.Enums;
using WinSpark.Domain.Models.AI;

namespace WinSpark.AI.Providers;

public sealed class OllamaProvider : BaseChatProvider
{
    public const string Id = "ollama";

    public OllamaProvider(HttpClient httpClient, Func<string?> apiKeyResolver, Func<string> baseUrlResolver, Func<string> modelResolver)
        : base(httpClient, apiKeyResolver, baseUrlResolver, modelResolver) { }

    public override string ProviderId => Id;
    public override string ProviderName => "Ollama";
    public override AIProviderKind Kind => AIProviderKind.Ollama;
    protected override bool SupportsKeylessAccess => true;

    public override bool IsAvailable => true;

    public override async Task<ChatCompletionResult> CompleteChatAsync(ChatCompletionRequest request, CancellationToken cancellationToken = default)
    {
        var model = request.Model ?? DefaultModel;
        var messages = request.Messages.Select(m => new { role = m.Role, content = m.Content }).ToList();
        var payload = new { model, messages, stream = false };

        using var httpRequest = new HttpRequestMessage(HttpMethod.Post, $"{BaseUrl.TrimEnd('/')}/api/chat")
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
            var content = doc.RootElement.GetProperty("message").GetProperty("content").GetString() ?? string.Empty;

            return new ChatCompletionResult
            {
                Success = true,
                Content = content,
                ProviderId = ProviderId,
                Model = model,
                PromptTokens = EstimateTokens(string.Join(" ", request.Messages.Select(m => m.Content))),
                CompletionTokens = EstimateTokens(content),
                EstimatedCostUsd = 0m
            };
        }
        catch (Exception ex)
        {
            return Failure(ProviderId, model, ex.Message);
        }
    }
}
