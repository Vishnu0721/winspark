using WinSpark.Domain.Entities;
using WinSpark.Domain.Models.AI;

namespace WinSpark.Domain.Interfaces.AI;

public interface IAiExecutionTraceService
{
    AiReplyDecision? LastAnalysisDecision { get; }
    AiReplyDecision? LastReplyDecision { get; }
    GptValidationResult? LastHealthCheck { get; }
    FailedReplyGenerationSnapshot? LastFailedReplyGeneration { get; }

    AiContextValidationResult ValidateContext(
        IntelligenceConversationContext context,
        ConversationStateSnapshot? state,
        IReadOnlyList<ExtractedConversationAction> actions,
        string? memorySnapshot);

    Task<AiGptCallRecord> ExecuteAsync(AiConversationGptRequest request, CancellationToken cancellationToken = default);
    Task RecordDecisionAsync(AiReplyDecision decision, CancellationToken cancellationToken = default);
    Task<GptValidationResult> RunGptValidationAsync(CancellationToken cancellationToken = default);
    Task<AiDiagnosticsAnalyticsSummary> GetAnalyticsAsync(CancellationToken cancellationToken = default);
    Task<AiExecutionTraceEntity?> GetTraceByIdAsync(string traceId, CancellationToken cancellationToken = default);
    ConversationAiDiagnostics BuildSessionDiagnostics();
    void RecordFailedReplyGeneration(FailedReplyGenerationSnapshot snapshot);
}
