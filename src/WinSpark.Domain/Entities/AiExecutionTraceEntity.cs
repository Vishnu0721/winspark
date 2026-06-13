namespace WinSpark.Domain.Entities;

public sealed class AiExecutionTraceEntity
{
    public long Id { get; init; }
    public string TraceId { get; init; } = Guid.NewGuid().ToString("N");
    public string OperationType { get; init; } = string.Empty;
    public string? ChatName { get; init; }
    public DateTime TimestampUtc { get; init; } = DateTime.UtcNow;
    public string ProviderRequested { get; init; } = string.Empty;
    public string ProviderUsed { get; init; } = string.Empty;
    public string ModelRequested { get; init; } = string.Empty;
    public string ModelUsed { get; init; } = string.Empty;
    public bool RequestSucceeded { get; init; }
    public string? FailureReason { get; init; }
    public int RetryCount { get; init; }
    public int RequestTokens { get; init; }
    public int ResponseTokens { get; init; }
    public double DurationMs { get; init; }
    public string? SystemPrompt { get; init; }
    public string? UserPrompt { get; init; }
    public string? ConversationHistory { get; init; }
    public string? MemorySnapshot { get; init; }
    public string? Topic { get; init; }
    public string? CommitmentsJson { get; init; }
    public string? QuestionsJson { get; init; }
    public string? ActionItemsJson { get; init; }
    public int PromptSizeChars { get; init; }
    public int PromptSizeTokens { get; init; }
    public string? RawResponse { get; init; }
    public string? ProcessedResponse { get; init; }
    public string ReplySource { get; init; } = string.Empty;
    public string? SelectionReason { get; init; }
    public string? ContextValidationJson { get; init; }
}

public static class AiExecutionOperationType
{
    public const string Analysis = "Analysis";
    public const string ReplyGeneration = "ReplyGeneration";
    public const string HealthCheck = "HealthCheck";
}

public static class AiReplySource
{
    public const string GPT55 = "GPT55";
    public const string Heuristic = "Heuristic";
    public const string Template = "Template";
    public const string Fallback = "Fallback";
}
