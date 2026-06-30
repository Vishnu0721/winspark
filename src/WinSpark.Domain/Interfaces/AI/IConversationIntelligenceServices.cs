using WinSpark.Domain.Models.AI;

namespace WinSpark.Domain.Interfaces.AI;

public interface IConversationContextService
{
    Task<IntelligenceConversationContext> ExtractWhatsAppContextAsync(CancellationToken cancellationToken = default);
}

public interface IConversationAnalysisService
{
    Task<ConversationAnalysisResult> AnalyzeAsync(ConversationAnalysisInput input, CancellationToken cancellationToken = default);
    ConversationAnalysisResult AnalyzeHeuristically(ConversationAnalysisInput input);
}

public interface IReplyGenerationService
{
    Task<SuggestedReply> GenerateReplyAsync(
        ConversationReplyInput input,
        CancellationToken cancellationToken = default,
        int maxAttempts = 3);
    Task<SuggestedReply> GenerateSandboxReplyAsync(string testMessage, CancellationToken cancellationToken = default);
}

public interface IConversationMemoryService
{
    void RecordContext(IntelligenceConversationContext context, ConversationAnalysisResult? analysis = null);
    void RecordMessages(IntelligenceConversationContext context);
    void RecordSuggestion(string chatName, string suggestedReply);
    void RecordAiReply(string chatName, string aiReply);
    void RecordSentReply(string chatName, string sentReply);
    void RecordPendingActions(string chatName, IReadOnlyList<ExtractedConversationAction> actions);
    void RecordApproval(string chatName, string approvedReply);
    ConversationMemoryEntry? GetMemory(string chatName);
    string BuildHistoryPrompt(string chatName);
    IReadOnlyList<string> GetRecentAiReplies(string chatName);
    IReadOnlyList<string> GetThreadMessages(string chatName);
    void RecordTopic(string chatName, string topic);
}

public interface IConversationStateService
{
    ConversationStateSnapshot GetState(string chatName);
    ConversationThreadState GetOrCreate(string chatId);
    ConversationThreadState UpdateState(string chatId, IReadOnlyList<WhatsAppMessage> messages);
    ConversationThreadState ApplyThreadTopic(string chatId, string topic);
    ConversationStateUpdateResult UpdateState(
        IntelligenceConversationContext context,
        ConversationAnalysisResult analysis,
        IReadOnlyList<ExtractedConversationAction> actions,
        IConversationMemoryService memory);
    string BuildStatePrompt(ConversationStateSnapshot state);
}

public interface IActionExtractionService
{
    IReadOnlyList<ExtractedConversationAction> ExtractHeuristicActions(IntelligenceConversationContext context);

    Task<IReadOnlyList<ExtractedConversationAction>> ExtractActionsAsync(
        IntelligenceConversationContext context,
        ConversationAnalysisResult analysis,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ConversationAutomationSuggestion>> SuggestAutomationsAsync(
        IntelligenceConversationContext context,
        ConversationAnalysisResult analysis,
        IReadOnlyList<ExtractedConversationAction> actions,
        CancellationToken cancellationToken = default);
}

public interface IConversationIntelligenceWorkflow
{
    Task<ConversationIntelligenceBundle> AnalyzeWhatsAppConversationAsync(string? chatId = null, CancellationToken cancellationToken = default);
    ConversationPromptDebugSnapshot? GetLastPromptDebug();
}

public interface IConversationIntelligenceCertificationService
{
    void RecordLiveAnalyzeRun(WhatsAppMonitorResult? monitor, ConversationIntelligenceBundle bundle);
    Task<ConversationCertificationReport> RunScenarioSuiteAsync(CancellationToken cancellationToken = default);
    Task<ConversationCertificationReport> BuildLiveScorecardAsync(CancellationToken cancellationToken = default);
    Task<ConversationCertificationReport> RunFullCertificationAsync(CancellationToken cancellationToken = default);
    ConversationCertificationReport? LastReport { get; }
    IReadOnlyList<ContextExtractionRecord> RecentContextRecords { get; }
}
