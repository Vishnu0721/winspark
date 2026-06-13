using System.Diagnostics;
using System.Text.Json;
using WinSpark.AI.Providers;
using WinSpark.Domain.Constants;
using WinSpark.Domain.Entities;
using WinSpark.Domain.Interfaces.AI;
using WinSpark.Domain.Interfaces.Repositories;
using WinSpark.Domain.Models.AI;
using WinSpark.Domain.Utilities;

namespace WinSpark.AI.Services.Conversation;

public sealed class AiExecutionTraceService : IAiExecutionTraceService
{
    private readonly IAIGateway _gateway;
    private readonly ISettingsRepository _settings;
    private readonly IAiExecutionTraceRepository _repository;
    private readonly ILogRepository _logRepository;

    public AiReplyDecision? LastAnalysisDecision { get; private set; }
    public AiReplyDecision? LastReplyDecision { get; private set; }
    public GptValidationResult? LastHealthCheck { get; private set; }
    public FailedReplyGenerationSnapshot? LastFailedReplyGeneration { get; private set; }

    public AiExecutionTraceService(
        IAIGateway gateway,
        ISettingsRepository settings,
        IAiExecutionTraceRepository repository,
        ILogRepository logRepository)
    {
        _gateway = gateway;
        _settings = settings;
        _repository = repository;
        _logRepository = logRepository;
    }

    public AiContextValidationResult ValidateContext(
        IntelligenceConversationContext context,
        ConversationStateSnapshot? state,
        IReadOnlyList<ExtractedConversationAction> actions,
        string? memorySnapshot) =>
        AiContextValidator.Validate(context, state, actions, memorySnapshot);

    public async Task<AiGptCallRecord> ExecuteAsync(AiConversationGptRequest request, CancellationToken cancellationToken = default)
    {
        var traceId = Guid.NewGuid().ToString("N");
        var sw = Stopwatch.StartNew();
        var promptText = (request.SystemPrompt ?? string.Empty) + (request.UserPrompt ?? string.Empty);
        var promptChars = promptText.Length;
        var promptTokens = AiTokenEstimator.Estimate(promptText);

        var providerRequested = _gateway.ActiveProviderId ?? GPT55TurboProvider.Id;
        var modelSetting = await _settings.GetValueAsync(WinSparkConstants.SettingsAiDefaultModel, cancellationToken).ConfigureAwait(false);
        var modelRequested = GPT55TurboProvider.NormalizeModelName(string.IsNullOrWhiteSpace(modelSetting) ? null : modelSetting);

        if (!_gateway.IsEnabled)
        {
            sw.Stop();
            var fail = "AI provider unavailable — AI is disabled";
            await PersistTraceAsync(traceId, request, providerRequested, string.Empty, modelRequested, string.Empty,
                false, fail, promptChars, promptTokens, 0, 0, sw.Elapsed.TotalMilliseconds, null, null, AiReplySource.Fallback, fail, cancellationToken).ConfigureAwait(false);
            return new AiGptCallRecord { TraceId = traceId, Success = false, FailureReason = fail, DurationMs = sw.Elapsed.TotalMilliseconds };
        }

        var messages = BuildChatMessages(request);
        var result = await _gateway.CompleteChatAsync(new ChatCompletionRequest
        {
            SystemPrompt = request.SystemPrompt,
            Messages = messages,
            MaxTokens = request.MaxTokens,
            Temperature = 0.3,
            Model = modelRequested
        }, cancellationToken).ConfigureAwait(false);

        sw.Stop();
        var raw = result.Content ?? string.Empty;
        var failure = result.Success ? null : result.ErrorMessage ?? "Empty or invalid response";

        await PersistTraceAsync(traceId, request, providerRequested, result.ProviderId, modelRequested, result.Model,
            result.Success, failure, promptChars, promptTokens,
            result.PromptTokens > 0 ? result.PromptTokens : promptTokens,
            result.CompletionTokens,
            sw.Elapsed.TotalMilliseconds, raw, raw,
            result.Success ? AiReplySource.GPT55 : AiReplySource.Fallback,
            result.Success ? "GPT call succeeded" : failure,
            cancellationToken).ConfigureAwait(false);

        return new AiGptCallRecord
        {
            TraceId = traceId,
            Success = result.Success,
            Content = result.Success ? raw : null,
            RawContent = raw,
            ProviderRequested = providerRequested,
            ProviderUsed = result.ProviderId,
            ModelRequested = modelRequested,
            ModelUsed = result.Model,
            PromptTokens = result.PromptTokens > 0 ? result.PromptTokens : promptTokens,
            ResponseTokens = result.CompletionTokens,
            DurationMs = sw.Elapsed.TotalMilliseconds,
            FailureReason = failure
        };
    }

    public async Task RecordDecisionAsync(AiReplyDecision decision, CancellationToken cancellationToken = default)
    {
        if (decision.OperationType == AiExecutionOperationType.Analysis)
            LastAnalysisDecision = decision;
        else if (decision.OperationType == AiExecutionOperationType.ReplyGeneration)
            LastReplyDecision = decision;

        var entity = new AiExecutionTraceEntity
        {
            TraceId = Guid.NewGuid().ToString("N"),
            OperationType = decision.OperationType,
            TimestampUtc = DateTime.UtcNow,
            ProviderUsed = decision.ProviderUsed ?? string.Empty,
            ModelUsed = decision.ModelUsed ?? string.Empty,
            RequestSucceeded = decision.ReplySource == AiReplySource.GPT55,
            FailureReason = decision.FailureReason,
            RetryCount = decision.RetryCount,
            RequestTokens = decision.PromptTokens,
            ResponseTokens = decision.ResponseTokens,
            DurationMs = decision.DurationMs,
            RawResponse = decision.RawGptResponse,
            ProcessedResponse = decision.ProcessedResponse,
            ReplySource = decision.ReplySource,
            SelectionReason = $"CallTrace={decision.TraceId} | {decision.SelectionReason}",
            ContextValidationJson = decision.ContextValidation is null ? null : JsonSerializer.Serialize(decision.ContextValidation)
        };

        await SafeInsertAsync(entity, cancellationToken).ConfigureAwait(false);
    }

    public async Task<GptValidationResult> RunGptValidationAsync(CancellationToken cancellationToken = default)
    {
        var call = await ExecuteAsync(new AiConversationGptRequest
        {
            OperationType = AiExecutionOperationType.HealthCheck,
            SystemPrompt = "Answer concisely.",
            UserPrompt = "What is 2+2?",
            MaxTokens = 20
        }, cancellationToken).ConfigureAwait(false);

        var success = call.Success && (call.RawContent?.Contains('4') ?? false);
        var result = new GptValidationResult
        {
            Success = success,
            Provider = call.ProviderUsed,
            Model = call.ModelUsed,
            LatencyMs = call.DurationMs,
            RawResponse = call.RawContent ?? string.Empty,
            FailureReason = success ? null : call.FailureReason ?? "Response did not contain expected answer '4'",
            TraceId = call.TraceId
        };

        LastHealthCheck = result;
        return result;
    }

    public Task<AiDiagnosticsAnalyticsSummary> GetAnalyticsAsync(CancellationToken cancellationToken = default) =>
        _repository.GetAnalyticsSummaryAsync(cancellationToken);

    public Task<AiExecutionTraceEntity?> GetTraceByIdAsync(string traceId, CancellationToken cancellationToken = default) =>
        _repository.GetByTraceIdAsync(traceId, cancellationToken);

    public ConversationAiDiagnostics BuildSessionDiagnostics() => new()
    {
        AnalysisDecision = LastAnalysisDecision,
        ReplyDecision = LastReplyDecision ?? new AiReplyDecision(),
        ContextValidation = LastReplyDecision?.ContextValidation ?? LastAnalysisDecision?.ContextValidation ?? new AiContextValidationResult(),
        LastHealthCheck = LastHealthCheck
    };

    public void RecordFailedReplyGeneration(FailedReplyGenerationSnapshot snapshot) =>
        LastFailedReplyGeneration = snapshot;

    private async Task PersistTraceAsync(
        string traceId,
        AiConversationGptRequest request,
        string providerRequested,
        string providerUsed,
        string modelRequested,
        string modelUsed,
        bool success,
        string? failure,
        int promptChars,
        int promptTokens,
        int requestTokens,
        int responseTokens,
        double durationMs,
        string? raw,
        string? processed,
        string replySource,
        string? selectionReason,
        CancellationToken cancellationToken)
    {
        await SafeInsertAsync(new AiExecutionTraceEntity
        {
            TraceId = traceId,
            OperationType = request.OperationType,
            ChatName = request.ChatName,
            ProviderRequested = providerRequested,
            ProviderUsed = providerUsed,
            ModelRequested = modelRequested,
            ModelUsed = modelUsed,
            RequestSucceeded = success,
            FailureReason = failure,
            RetryCount = request.RetryAttempt,
            RequestTokens = requestTokens,
            ResponseTokens = responseTokens,
            DurationMs = durationMs,
            SystemPrompt = request.SystemPrompt,
            UserPrompt = request.UserPrompt,
            ConversationHistory = request.ConversationHistory,
            MemorySnapshot = request.MemorySnapshot,
            Topic = request.Topic,
            CommitmentsJson = request.CommitmentsJson,
            QuestionsJson = request.QuestionsJson,
            ActionItemsJson = request.ActionItemsJson,
            PromptSizeChars = promptChars,
            PromptSizeTokens = promptTokens,
            RawResponse = raw,
            ProcessedResponse = processed,
            ReplySource = replySource,
            SelectionReason = selectionReason,
            ContextValidationJson = request.ContextValidation is null ? null : JsonSerializer.Serialize(request.ContextValidation)
        }, cancellationToken).ConfigureAwait(false);
    }

    private async Task SafeInsertAsync(AiExecutionTraceEntity entity, CancellationToken cancellationToken)
    {
        try
        {
            await _repository.InsertAsync(entity, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            await LogTraceCollisionAsync(entity.TraceId, ex.Message).ConfigureAwait(false);
        }
    }

    private async Task LogTraceCollisionAsync(string traceId, string message)
    {
        try
        {
            await _logRepository.InsertAsync(new LogEntity
            {
                Level = "Warning",
                Message = $"Trace save failed (non-fatal): TraceId={traceId} — {message}",
                Source = nameof(AiExecutionTraceService),
                TimestampUtc = DateTime.UtcNow
            }).ConfigureAwait(false);
        }
        catch
        {
            // Trace logging must never block analysis.
        }
    }

    private static List<ChatMessage> BuildChatMessages(AiConversationGptRequest request)
    {
        var messages = new List<ChatMessage>();
        if (request.ChatThread.Count > 0)
            messages.AddRange(request.ChatThread);

        if (!string.IsNullOrWhiteSpace(request.UserPrompt))
            messages.Add(new ChatMessage { Role = "user", Content = request.UserPrompt });

        return messages.Count > 0
            ? messages
            : [new ChatMessage { Role = "user", Content = request.UserPrompt }];
    }
}
