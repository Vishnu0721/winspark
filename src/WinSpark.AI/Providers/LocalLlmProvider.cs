using WinSpark.Domain.Enums;
using WinSpark.Domain.Models.AI;

namespace WinSpark.AI.Providers;

public sealed class LocalLlmProvider : BaseChatProvider
{
    public const string Id = "local";

    public LocalLlmProvider(HttpClient httpClient, Func<string?> apiKeyResolver, Func<string> baseUrlResolver, Func<string> modelResolver)
        : base(httpClient, apiKeyResolver, baseUrlResolver, modelResolver) { }

    public override string ProviderId => Id;
    public override string ProviderName => "Local LLM";
    public override AIProviderKind Kind => AIProviderKind.LocalLlm;
    protected override bool SupportsKeylessAccess => true;

    public override bool IsAvailable => true;

    public override Task<ChatCompletionResult> CompleteChatAsync(ChatCompletionRequest request, CancellationToken cancellationToken = default)
    {
        var model = request.Model ?? DefaultModel;
        var lastMessage = request.Messages.LastOrDefault()?.Content ?? string.Empty;

        var content = $"[Local LLM - {model}] Processed: {lastMessage[..Math.Min(lastMessage.Length, 200)]}";
        return Task.FromResult(new ChatCompletionResult
        {
            Success = true,
            Content = content,
            ProviderId = ProviderId,
            Model = model,
            PromptTokens = EstimateTokens(lastMessage),
            CompletionTokens = EstimateTokens(content),
            EstimatedCostUsd = 0m
        });
    }
}
