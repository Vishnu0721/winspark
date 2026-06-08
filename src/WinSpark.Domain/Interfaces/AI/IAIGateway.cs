using WinSpark.Domain.Models.AI;

namespace WinSpark.Domain.Interfaces.AI;

public interface IAIGateway
{
    bool IsEnabled { get; }
    string? ActiveProviderId { get; }
    IReadOnlyList<IAIProvider> GetProviders();
    Task SetEnabledAsync(bool enabled, CancellationToken cancellationToken = default);
    Task SetActiveProviderAsync(string providerId, CancellationToken cancellationToken = default);
    Task<ChatCompletionResult> CompleteChatAsync(ChatCompletionRequest request, CancellationToken cancellationToken = default);
    Task<float[]> GenerateEmbeddingAsync(string text, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<ProviderHealthStatus>> CheckAllProvidersHealthAsync(CancellationToken cancellationToken = default);
    Task<AIUsageSummary> GetUsageSummaryAsync(DateTime? sinceUtc = null, CancellationToken cancellationToken = default);
}
