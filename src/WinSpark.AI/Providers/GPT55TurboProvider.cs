using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using WinSpark.Domain.Enums;
using WinSpark.Domain.Models.AI;

namespace WinSpark.AI.Providers;

/// <summary>
/// OpenAI-compatible chat provider for GPT-5.5 Turbo (configurable model name and base URL).
/// </summary>
public sealed class GPT55TurboProvider : BaseChatProvider
{
    public const string Id = "gpt55-turbo";
    public const string DefaultModelName = "gpt-4o-mini";
    public const string BrandedModelAlias = "gpt-5.5";

    private static readonly string[] ApiModelFallbackChain =
    [
        "gpt-4o-mini",
        "gpt-4o",
        "gpt-3.5-turbo"
    ];

    /// <summary>Maps UI/branded names to the first OpenAI model id to try.</summary>
    public static string NormalizeModelName(string? model) =>
        string.IsNullOrWhiteSpace(model) ? DefaultModelName : model.Trim() switch
        {
            "gpt-5.5-turbo" or "gpt55-turbo" or BrandedModelAlias => DefaultModelName,
            _ => model.Trim()
        };

    public static IReadOnlyList<string> BuildModelTryOrder(string? configuredModel)
    {
        var primary = NormalizeModelName(configuredModel);
        return ApiModelFallbackChain
            .Prepend(primary)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public GPT55TurboProvider(HttpClient httpClient, Func<string?> apiKeyResolver, Func<string> baseUrlResolver, Func<string> modelResolver)
        : base(httpClient, apiKeyResolver, baseUrlResolver, modelResolver) { }

    public override string ProviderId => Id;
    public override string ProviderName => "GPT-5.5 Turbo";
    public override AIProviderKind Kind => AIProviderKind.OpenAI;

    public override async Task<ChatCompletionResult> CompleteChatAsync(ChatCompletionRequest request, CancellationToken cancellationToken = default)
    {
        var apiKey = ApiKey;
        if (string.IsNullOrWhiteSpace(apiKey))
            return Failure(ProviderId, DefaultModelName, "GPT-5.5 Turbo API key is not configured.");

        var models = BuildModelTryOrder(string.IsNullOrWhiteSpace(request.Model) ? DefaultModel : request.Model);
        ChatCompletionResult? lastFailure = null;

        foreach (var model in models)
        {
            var attempt = await TryCompleteAsync(request, apiKey, model, cancellationToken).ConfigureAwait(false);
            if (attempt.Success && !string.IsNullOrWhiteSpace(attempt.Content))
                return attempt;

            lastFailure = attempt;
            if (!ShouldTryNextModel(attempt.ErrorMessage))
                break;
        }

        return lastFailure ?? Failure(ProviderId, DefaultModelName, "GPT-5.5 Turbo request failed.");
    }

    private async Task<ChatCompletionResult> TryCompleteAsync(
        ChatCompletionRequest request,
        string apiKey,
        string model,
        CancellationToken cancellationToken)
    {
        var messages = new List<object>();
        if (!string.IsNullOrWhiteSpace(request.SystemPrompt))
            messages.Add(new { role = "system", content = request.SystemPrompt });
        foreach (var msg in request.Messages)
            messages.Add(new { role = msg.Role, content = msg.Content });

        var maxTokens = Math.Max(request.MaxTokens ?? 1024, 256);
        var payloads = new[]
        {
            new Dictionary<string, object?>
            {
                ["model"] = model,
                ["messages"] = messages,
                ["max_completion_tokens"] = maxTokens,
                ["temperature"] = request.Temperature is > 0 and < 2 ? request.Temperature : 0.3
            },
            new Dictionary<string, object?>
            {
                ["model"] = model,
                ["messages"] = messages,
                ["max_tokens"] = maxTokens,
                ["temperature"] = request.Temperature is > 0 and < 2 ? request.Temperature : 0.3
            }
        };

        string? lastError = null;
        foreach (var payload in payloads)
        {
            try
            {
                using var httpRequest = new HttpRequestMessage(HttpMethod.Post, $"{BaseUrl.TrimEnd('/')}/chat/completions");
                httpRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
                httpRequest.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");

                using var response = await HttpClient.SendAsync(httpRequest, cancellationToken).ConfigureAwait(false);
                var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                if (!response.IsSuccessStatusCode)
                {
                    lastError = body;
                    if (!ShouldTryAlternateTokenParam(body))
                        return Failure(ProviderId, model, body);
                    continue;
                }

                using var doc = JsonDocument.Parse(body);
                var content = ExtractMessageContent(doc.RootElement);
                var usage = doc.RootElement.TryGetProperty("usage", out var usageEl) ? usageEl : default;
                var promptTokens = usage.ValueKind != JsonValueKind.Undefined && usage.TryGetProperty("prompt_tokens", out var pt) ? pt.GetInt32() : EstimateTokens(request.Messages.LastOrDefault()?.Content ?? "");
                var completionTokens = usage.ValueKind != JsonValueKind.Undefined && usage.TryGetProperty("completion_tokens", out var ct) ? ct.GetInt32() : EstimateTokens(content);

                if (string.IsNullOrWhiteSpace(content))
                {
                    lastError = "Empty content in OpenAI response";
                    continue;
                }

                return new ChatCompletionResult
                {
                    Success = true,
                    Content = content,
                    ProviderId = ProviderId,
                    Model = model,
                    PromptTokens = promptTokens,
                    CompletionTokens = completionTokens,
                    EstimatedCostUsd = (promptTokens * 0.000003m) + (completionTokens * 0.000015m)
                };
            }
            catch (Exception ex)
            {
                lastError = ex.Message;
            }
        }

        return Failure(ProviderId, model, lastError ?? "GPT-5.5 Turbo request failed.");
    }

    private static string ExtractMessageContent(JsonElement root)
    {
        if (!root.TryGetProperty("choices", out var choices) || choices.GetArrayLength() == 0)
            return string.Empty;

        var message = choices[0].GetProperty("message");
        if (message.TryGetProperty("content", out var contentEl))
        {
            if (contentEl.ValueKind == JsonValueKind.String)
                return contentEl.GetString() ?? string.Empty;

            if (contentEl.ValueKind == JsonValueKind.Array)
            {
                var parts = new List<string>();
                foreach (var part in contentEl.EnumerateArray())
                {
                    if (part.TryGetProperty("text", out var text))
                        parts.Add(text.GetString() ?? string.Empty);
                }

                return string.Join("\n", parts.Where(p => !string.IsNullOrWhiteSpace(p)));
            }
        }

        return string.Empty;
    }

    private static bool ShouldTryNextModel(string? error) =>
        !string.IsNullOrWhiteSpace(error) &&
        (error.Contains("model", StringComparison.OrdinalIgnoreCase) ||
         error.Contains("does not exist", StringComparison.OrdinalIgnoreCase) ||
         error.Contains("not found", StringComparison.OrdinalIgnoreCase) ||
         error.Contains("max_completion_tokens", StringComparison.OrdinalIgnoreCase) ||
         error.Contains("max_tokens", StringComparison.OrdinalIgnoreCase));

    private static bool ShouldTryAlternateTokenParam(string error) =>
        error.Contains("max_completion_tokens", StringComparison.OrdinalIgnoreCase) ||
        error.Contains("max_tokens", StringComparison.OrdinalIgnoreCase) ||
        error.Contains("Unsupported parameter", StringComparison.OrdinalIgnoreCase);

    public override async Task<ProviderHealthStatus> GetHealthAsync(CancellationToken cancellationToken = default)
    {
        return await CompleteChatAsync(new ChatCompletionRequest
        {
            Messages = [new ChatMessage { Role = "user", Content = "Reply with exactly: ok" }],
            MaxTokens = 512,
            Temperature = 0
        }, cancellationToken).ConfigureAwait(false) switch
        {
            { Success: true } result => new ProviderHealthStatus
            {
                ProviderId = ProviderId,
                IsHealthy = true,
                IsConfigured = true,
                Message = $"Healthy (model: {result.Model})",
                Latency = TimeSpan.Zero
            },
            { Success: false } result => new ProviderHealthStatus
            {
                ProviderId = ProviderId,
                IsHealthy = false,
                IsConfigured = !string.IsNullOrWhiteSpace(ApiKey),
                Message = TruncateError(result.ErrorMessage ?? "Health check failed"),
                Latency = TimeSpan.Zero
            }
        };
    }

    private static string TruncateError(string error) =>
        error.Length <= 240 ? error : error[..240] + "...";
}
