namespace WinSpark.Domain.Models.AI;

public sealed class AiContextValidationResult
{
    public bool IsValid { get; init; }
    public bool HasLatestMessage { get; init; }
    public int HistoryCount { get; init; }
    public bool HasTopic { get; init; }
    public bool HasMemory { get; init; }
    public int CommitmentCount { get; init; }
    public int QuestionCount { get; init; }
    public int ActionItemCount { get; init; }
    public IReadOnlyList<string> Warnings { get; init; } = [];
}

public sealed class AiConversationGptRequest
{
    public string OperationType { get; init; } = string.Empty;
    public string ChatName { get; init; } = string.Empty;
    public string SystemPrompt { get; init; } = string.Empty;
    public string UserPrompt { get; init; } = string.Empty;
    public string? ConversationHistory { get; init; }
    public IReadOnlyList<ChatMessage> ChatThread { get; init; } = [];
    public string? MemorySnapshot { get; init; }
    public string? Topic { get; init; }
    public string? CommitmentsJson { get; init; }
    public string? QuestionsJson { get; init; }
    public string? ActionItemsJson { get; init; }
    public AiContextValidationResult? ContextValidation { get; init; }
    public int MaxTokens { get; init; } = 400;
    public int RetryAttempt { get; init; }
}

public sealed class AiGptCallRecord
{
    public string TraceId { get; init; } = string.Empty;
    public bool Success { get; init; }
    public string? Content { get; init; }
    public string? RawContent { get; init; }
    public string ProviderRequested { get; init; } = string.Empty;
    public string ProviderUsed { get; init; } = string.Empty;
    public string ModelRequested { get; init; } = string.Empty;
    public string ModelUsed { get; init; } = string.Empty;
    public int PromptTokens { get; init; }
    public int ResponseTokens { get; init; }
    public double DurationMs { get; init; }
    public string? FailureReason { get; init; }
}

public sealed class AiReplyDecision
{
    public string TraceId { get; init; } = string.Empty;
    public string OperationType { get; init; } = string.Empty;
    public string ReplySource { get; init; } = string.Empty;
    public string? FailureReason { get; init; }
    public string SelectionReason { get; init; } = string.Empty;
    public string? RawGptResponse { get; init; }
    public string ProcessedResponse { get; init; } = string.Empty;
    public string? ProviderUsed { get; init; }
    public string? ModelUsed { get; init; }
    public int PromptTokens { get; init; }
    public int ResponseTokens { get; init; }
    public double DurationMs { get; init; }
    public int RetryCount { get; init; }
    public AiContextValidationResult? ContextValidation { get; init; }
    public bool GptRequestSent { get; init; }
    public bool GptResponseReceived { get; init; }
    public int RawResponseLength { get; init; }
    public bool IsLowQuality { get; init; }
}

public sealed class FailedReplyGenerationSnapshot
{
    public DateTime CapturedAtUtc { get; init; } = DateTime.UtcNow;
    public string LatestMessage { get; init; } = string.Empty;
    public string UserPrompt { get; init; } = string.Empty;
    public string SystemPrompt { get; init; } = string.Empty;
    public bool GptRequestSent { get; init; }
    public string? GptRawResponse { get; init; }
    public string? QualityResult { get; init; }
    public string PipelineStage { get; init; } = string.Empty;
    public string? FailureReason { get; init; }
    public string FinalReply { get; init; } = string.Empty;
    public string FinalSource { get; init; } = string.Empty;
}

public sealed class GptValidationResult
{
    public bool Success { get; init; }
    public string Provider { get; init; } = string.Empty;
    public string Model { get; init; } = string.Empty;
    public double LatencyMs { get; init; }
    public string RawResponse { get; init; } = string.Empty;
    public string? FailureReason { get; init; }
    public string TraceId { get; init; } = string.Empty;
}

public sealed class AiDiagnosticsAnalyticsSummary
{
    public int TotalCalls { get; init; }
    public double GptUsagePercent { get; init; }
    public double FallbackUsagePercent { get; init; }
    public double AveragePromptTokens { get; init; }
    public double AverageResponseTokens { get; init; }
    public double AverageLatencyMs { get; init; }
    public string TopFailureReason { get; init; } = string.Empty;
    public string Summary { get; init; } = string.Empty;
}

public sealed class ConversationAiDiagnostics
{
    public AiReplyDecision? AnalysisDecision { get; init; }
    public AiReplyDecision ReplyDecision { get; init; } = new();
    public AiContextValidationResult ContextValidation { get; init; } = new();
    public AiDiagnosticsAnalyticsSummary Analytics { get; init; } = new();
    public GptValidationResult? LastHealthCheck { get; init; }
}
