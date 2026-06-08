using System.Diagnostics;
using System.Net.Http.Json;
using System.Text.Json;
using WinSpark.Domain.Enums;
using WinSpark.Domain.Interfaces.AI;
using WinSpark.Domain.Models.AI;

namespace WinSpark.AI.Providers;

public abstract class BaseChatProvider : IChatProvider, IEmbeddingProvider
{
    protected readonly HttpClient HttpClient;
    private readonly Func<string?> _apiKeyResolver;
    private readonly Func<string> _baseUrlResolver;
    private readonly Func<string> _modelResolver;

    protected BaseChatProvider(
        HttpClient httpClient,
        Func<string?> apiKeyResolver,
        Func<string> baseUrlResolver,
        Func<string> modelResolver)
    {
        HttpClient = httpClient;
        _apiKeyResolver = apiKeyResolver;
        _baseUrlResolver = baseUrlResolver;
        _modelResolver = modelResolver;
    }

    public abstract string ProviderId { get; }
    public abstract string ProviderName { get; }
    public abstract AIProviderKind Kind { get; }

    public virtual bool IsAvailable => !string.IsNullOrWhiteSpace(_apiKeyResolver()) || SupportsKeylessAccess;

    protected virtual bool SupportsKeylessAccess => false;

    protected string? ApiKey => _apiKeyResolver();
    protected string BaseUrl => _baseUrlResolver();
    protected string DefaultModel => _modelResolver();

    public virtual async Task<ProviderHealthStatus> GetHealthAsync(CancellationToken cancellationToken = default)
    {
        var sw = Stopwatch.StartNew();
        if (!IsAvailable)
        {
            return new ProviderHealthStatus
            {
                ProviderId = ProviderId,
                IsHealthy = false,
                IsConfigured = false,
                Message = "Provider is not configured.",
                Latency = sw.Elapsed
            };
        }

        try
        {
            var result = await CompleteChatAsync(new ChatCompletionRequest
            {
                Messages = [new ChatMessage { Role = "user", Content = "ping" }],
                MaxTokens = 5
            }, cancellationToken).ConfigureAwait(false);

            return new ProviderHealthStatus
            {
                ProviderId = ProviderId,
                IsHealthy = result.Success,
                IsConfigured = true,
                Message = result.Success ? "Healthy" : result.ErrorMessage ?? "Unhealthy",
                Latency = sw.Elapsed
            };
        }
        catch (Exception ex)
        {
            return new ProviderHealthStatus
            {
                ProviderId = ProviderId,
                IsHealthy = false,
                IsConfigured = IsAvailable,
                Message = ex.Message,
                Latency = sw.Elapsed
            };
        }
    }

    public abstract Task<ChatCompletionResult> CompleteChatAsync(ChatCompletionRequest request, CancellationToken cancellationToken = default);

    public virtual Task<float[]> GenerateEmbeddingAsync(string text, CancellationToken cancellationToken = default)
    {
        var hash = text.GetHashCode();
        var vector = new float[8];
        for (var i = 0; i < vector.Length; i++)
            vector[i] = ((hash >> (i % 32)) & 0xFF) / 255f;
        return Task.FromResult(vector);
    }

    protected static ChatCompletionResult Failure(string providerId, string model, string error) =>
        new() { Success = false, ProviderId = providerId, Model = model, ErrorMessage = error };

    protected static async Task<T?> ReadJsonAsync<T>(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<T>(cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    protected static int EstimateTokens(string text) => Math.Max(1, text.Length / 4);
}
