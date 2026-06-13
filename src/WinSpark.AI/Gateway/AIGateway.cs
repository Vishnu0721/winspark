using Microsoft.Extensions.Logging;
using WinSpark.AI.Services;
using WinSpark.Domain.Constants;
using WinSpark.Domain.Entities;
using WinSpark.Domain.Interfaces.AI;
using WinSpark.Domain.Interfaces.Repositories;
using WinSpark.Domain.Models.AI;

namespace WinSpark.AI.Gateway;

public sealed class AIGateway : IAIGateway
{
    private readonly IReadOnlyList<IChatProvider> _providers;
    private readonly IAIProviderRepository _providerRepository;
    private readonly IAIUsageRepository _usageRepository;
    private readonly ISettingsRepository _settingsRepository;
    private readonly RateLimiter _rateLimiter;
    private readonly ILogger<AIGateway> _logger;
    private readonly object _lock = new();
    private string? _activeProviderId;
    private bool _isEnabled;

    public AIGateway(
        IEnumerable<IChatProvider> providers,
        IAIProviderRepository providerRepository,
        IAIUsageRepository usageRepository,
        ISettingsRepository settingsRepository,
        RateLimiter rateLimiter,
        ILogger<AIGateway> logger)
    {
        _providers = providers.ToList();
        _providerRepository = providerRepository;
        _usageRepository = usageRepository;
        _settingsRepository = settingsRepository;
        _rateLimiter = rateLimiter;
        _logger = logger;
    }

    public bool IsEnabled => _isEnabled;
    public string? ActiveProviderId => _activeProviderId;

    public IReadOnlyList<IAIProvider> GetProviders() => _providers.Cast<IAIProvider>().ToList();

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        var enabled = await _settingsRepository.GetValueAsync(WinSparkConstants.SettingsAiEnabled, cancellationToken).ConfigureAwait(false);
        _isEnabled = enabled is not "false" and not "0";

        var active = await _settingsRepository.GetValueAsync(WinSparkConstants.SettingsAiActiveProvider, cancellationToken).ConfigureAwait(false);
        _activeProviderId = string.IsNullOrWhiteSpace(active) ? _providers.FirstOrDefault(p => p.IsAvailable)?.ProviderId : active;

        await SeedDefaultProvidersAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task SetEnabledAsync(bool enabled, CancellationToken cancellationToken = default)
    {
        _isEnabled = enabled;
        await _settingsRepository.SetValueAsync(WinSparkConstants.SettingsAiEnabled, enabled ? "true" : "false", cancellationToken).ConfigureAwait(false);
    }

    public async Task SetActiveProviderAsync(string providerId, CancellationToken cancellationToken = default)
    {
        lock (_lock) { _activeProviderId = providerId; }
        await _settingsRepository.SetValueAsync(WinSparkConstants.SettingsAiActiveProvider, providerId, cancellationToken).ConfigureAwait(false);
    }

    public async Task<ChatCompletionResult> CompleteChatAsync(ChatCompletionRequest request, CancellationToken cancellationToken = default)
    {
        if (!_isEnabled)
            return new ChatCompletionResult { Success = false, ErrorMessage = "AI is disabled." };

        var rateLimitStr = await _settingsRepository.GetValueAsync(WinSparkConstants.SettingsAiRateLimitPerMinute, cancellationToken).ConfigureAwait(false);
        var rateLimit = int.TryParse(rateLimitStr, out var rl) ? rl : WinSparkConstants.DefaultAiRateLimitPerMinute;
        if (!_rateLimiter.TryAcquire(rateLimit))
            return new ChatCompletionResult { Success = false, ErrorMessage = "AI rate limit exceeded." };

        var ordered = GetOrderedProviders();
        foreach (var provider in ordered)
        {
            if (!provider.IsAvailable)
                continue;

            var result = await provider.CompleteChatAsync(request, cancellationToken).ConfigureAwait(false);
            await RecordUsageAsync(provider.ProviderId, result, "chat", cancellationToken).ConfigureAwait(false);

            if (result.Success)
            {
                if (ChatResponseQuality.IsEchoOrStub(result.Content, request))
                {
                    _logger.LogWarning(
                        "Provider {ProviderId} returned echo/stub content — trying failover.",
                        provider.ProviderId);
                    continue;
                }

                return result;
            }

            _logger.LogWarning("Provider {ProviderId} failed: {Error}. Trying failover.", provider.ProviderId, result.ErrorMessage);
        }

        return new ChatCompletionResult { Success = false, ErrorMessage = "All AI providers failed or are unavailable." };
    }

    public async Task<float[]> GenerateEmbeddingAsync(string text, CancellationToken cancellationToken = default)
    {
        if (!_isEnabled)
            return [];

        foreach (var provider in GetOrderedProviders().OfType<IEmbeddingProvider>())
        {
            if (!provider.IsAvailable)
                continue;

            try
            {
                return await provider.GenerateEmbeddingAsync(text, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Embedding failed for provider {ProviderId}", provider.ProviderId);
            }
        }

        return [];
    }

    public async Task<IReadOnlyList<ProviderHealthStatus>> CheckAllProvidersHealthAsync(CancellationToken cancellationToken = default)
    {
        var results = new List<ProviderHealthStatus>();
        foreach (var provider in _providers)
            results.Add(await provider.GetHealthAsync(cancellationToken).ConfigureAwait(false));
        return results;
    }

    public Task<AIUsageSummary> GetUsageSummaryAsync(DateTime? sinceUtc = null, CancellationToken cancellationToken = default) =>
        _usageRepository.GetSummaryAsync(sinceUtc, cancellationToken);

    private IReadOnlyList<IChatProvider> GetOrderedProviders()
    {
        lock (_lock)
        {
            if (!string.IsNullOrWhiteSpace(_activeProviderId))
            {
                var primary = _providers.FirstOrDefault(p => p.ProviderId.Equals(_activeProviderId, StringComparison.OrdinalIgnoreCase));
                if (primary is not null)
                    return _providers.OrderByDescending(p => p.ProviderId == primary.ProviderId).ThenByDescending(p => p.IsAvailable).ToList();
            }
        }

        return _providers.OrderByDescending(p => p.IsAvailable).ToList();
    }

    private async Task RecordUsageAsync(string providerId, ChatCompletionResult result, string operation, CancellationToken cancellationToken)
    {
        await _usageRepository.InsertAsync(new AIUsageEntity
        {
            ProviderId = providerId,
            Model = result.Model,
            Operation = operation,
            PromptTokens = result.PromptTokens,
            CompletionTokens = result.CompletionTokens,
            EstimatedCostUsd = result.EstimatedCostUsd,
            Success = result.Success,
            ErrorMessage = result.ErrorMessage,
            OccurredAtUtc = DateTime.UtcNow
        }, cancellationToken).ConfigureAwait(false);
    }

    private async Task SeedDefaultProvidersAsync(CancellationToken cancellationToken)
    {
        var defaults = new[]
        {
            (Providers.GPT55TurboProvider.Id, "GPT-5.5 Turbo", "OpenAI", "https://api.openai.com/v1", Providers.GPT55TurboProvider.DefaultModelName, 0), // model id: gpt-5.5
            (Providers.OpenAIProvider.Id, "OpenAI", "OpenAI", "https://api.openai.com/v1", "gpt-4o-mini", 1),
            (Providers.AnthropicProvider.Id, "Anthropic Claude", "Anthropic", "https://api.anthropic.com/v1", "claude-3-5-haiku-20241022", 2),
            (Providers.GeminiProvider.Id, "Google Gemini", "Gemini", "https://generativelanguage.googleapis.com/v1beta", "gemini-1.5-flash", 3),
            (Providers.OllamaProvider.Id, "Ollama", "Ollama", "http://localhost:11434", "llama3.2", 4),
            (Providers.LocalLlmProvider.Id, "Local LLM", "LocalLlm", "local://", "local-model", 5)
        };

        foreach (var (id, name, kind, url, model, priority) in defaults)
        {
            if (await _providerRepository.GetByProviderIdAsync(id, cancellationToken).ConfigureAwait(false) is not null)
                continue;

            await _providerRepository.UpsertAsync(new AIProviderEntity
            {
                ProviderId = id,
                DisplayName = name,
                ProviderKind = kind,
                IsEnabled = id is Providers.GPT55TurboProvider.Id or Providers.OpenAIProvider.Id
                    or Providers.LocalLlmProvider.Id or Providers.OllamaProvider.Id,
                IsPrimary = id == Providers.GPT55TurboProvider.Id,
                BaseUrl = url,
                DefaultModel = model,
                Priority = priority,
                CreatedAtUtc = DateTime.UtcNow,
                UpdatedAtUtc = DateTime.UtcNow
            }, cancellationToken).ConfigureAwait(false);
        }
    }
}
