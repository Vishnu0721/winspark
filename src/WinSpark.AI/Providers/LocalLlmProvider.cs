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
        return Task.FromResult(Failure(
            ProviderId,
            model,
            "Local LLM stub cannot generate replies — configure OpenAI, GPT-5.5 Turbo, or Ollama."));
    }
}
