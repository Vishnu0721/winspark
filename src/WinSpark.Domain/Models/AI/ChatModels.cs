namespace WinSpark.Domain.Models.AI;

public sealed class ChatMessage
{
    public string Role { get; init; } = "user";
    public string Content { get; init; } = string.Empty;
}

public sealed class ChatCompletionRequest
{
    public string? Model { get; init; }
    public IReadOnlyList<ChatMessage> Messages { get; init; } = [];
    public int? MaxTokens { get; init; }
    public double Temperature { get; init; } = 0.7;
    public string? SystemPrompt { get; init; }
}

public sealed class ChatCompletionResult
{
    public bool Success { get; init; }
    public string Content { get; init; } = string.Empty;
    public string ProviderId { get; init; } = string.Empty;
    public string Model { get; init; } = string.Empty;
    public int PromptTokens { get; init; }
    public int CompletionTokens { get; init; }
    public decimal EstimatedCostUsd { get; init; }
    public string? ErrorMessage { get; init; }
}

public sealed class ProviderHealthStatus
{
    public string ProviderId { get; init; } = string.Empty;
    public bool IsHealthy { get; init; }
    public bool IsConfigured { get; init; }
    public string Message { get; init; } = string.Empty;
    public DateTime CheckedAtUtc { get; init; } = DateTime.UtcNow;
    public TimeSpan? Latency { get; init; }
}

public sealed class AIUsageSummary
{
    public int TotalRequests { get; init; }
    public int TotalPromptTokens { get; init; }
    public int TotalCompletionTokens { get; init; }
    public decimal TotalEstimatedCostUsd { get; init; }
    public IReadOnlyDictionary<string, int> RequestsByProvider { get; init; } = new Dictionary<string, int>();
}
