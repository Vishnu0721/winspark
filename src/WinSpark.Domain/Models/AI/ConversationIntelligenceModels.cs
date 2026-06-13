namespace WinSpark.Domain.Models.AI;

public sealed class IntelligenceConversationContext
{
    public string ChatName { get; init; } = string.Empty;
    public IReadOnlyList<string> Participants { get; init; } = [];
    public string LatestMessage { get; init; } = string.Empty;
    public string LatestSender { get; init; } = string.Empty;
    public string? LatestTimestamp { get; init; }
    public IReadOnlyList<string> PreviousMessages { get; init; } = [];
    public IReadOnlyList<WhatsAppMessage> WhatsAppThread { get; init; } = [];
    public string Summary { get; init; } = string.Empty;
    public double Confidence { get; init; }
    public DateTime CapturedAtUtc { get; init; } = DateTime.UtcNow;
}

public sealed class ConversationAnalysisResult
{
    public string Intent { get; init; } = string.Empty;
    public string Topic { get; init; } = string.Empty;
    public string Sentiment { get; init; } = string.Empty;
    public string Priority { get; init; } = string.Empty;
    public bool ActionRequired { get; init; }
    public double Confidence { get; init; }
    public string Summary { get; init; } = string.Empty;
}

public sealed class SuggestedReply
{
    public string Body { get; init; } = string.Empty;
    public string Tone { get; init; } = "Professional";
    public double Confidence { get; init; }
    public string Reasoning { get; init; } = string.Empty;
    public string Source { get; init; } = string.Empty;
    public bool IsLowQuality { get; init; }
    public string? RawGptResponse { get; init; }
}

public sealed class ExtractedConversationAction
{
    public string Task { get; init; } = string.Empty;
    public string? Deadline { get; init; }
    public string ActionType { get; init; } = string.Empty;
    public double Confidence { get; init; }
}

public sealed class ConversationMemoryEntry
{
    public string ChatName { get; init; } = string.Empty;
    public string Summary { get; init; } = string.Empty;
    public string? LastSuggestedReply { get; init; }
    public string? LastSentReply { get; init; }
    public IReadOnlyList<string> RecentMessages { get; init; } = [];
    public IReadOnlyList<string> RecentAiReplies { get; init; } = [];
    public IReadOnlyList<ExtractedConversationAction> PendingActionItems { get; init; } = [];
    public IReadOnlyList<string> PreviousApprovals { get; init; } = [];
    public IReadOnlyList<string> ActiveTopics { get; init; } = [];
    public IReadOnlyList<string> AiDrafts { get; init; } = [];
    public DateTime UpdatedAtUtc { get; init; } = DateTime.UtcNow;
}

public sealed class ConversationAnalysisInput
{
    public IntelligenceConversationContext Context { get; init; } = new();
    public IReadOnlyList<ExtractedConversationAction> ActionItems { get; init; } = [];
}

public sealed class ConversationReplyInput
{
    public IntelligenceConversationContext Context { get; init; } = new();
    public ConversationAnalysisResult Analysis { get; init; } = new();
    public IReadOnlyList<ExtractedConversationAction> ActionItems { get; init; } = [];
    public ConversationStateSnapshot State { get; init; } = new();
}

public sealed class ConversationStateSnapshot
{
    public string ChatName { get; init; } = string.Empty;
    public string ActiveTopic { get; init; } = "General";
    public IReadOnlyList<string> TopicHistory { get; init; } = [];
    public IReadOnlyList<ConversationQuestion> OpenQuestions { get; init; } = [];
    public IReadOnlyList<ConversationQuestion> AnsweredQuestions { get; init; } = [];
    public IReadOnlyList<ConversationCommitment> Commitments { get; init; } = [];
    public IReadOnlyList<ExtractedConversationAction> PendingTasks { get; init; } = [];
    public bool WaitingForUser { get; init; }
    public bool WaitingForContact { get; init; }
    public ConversationHealth Health { get; init; } = new();
    public IReadOnlyList<ConversationFollowUpSuggestion> FollowUpSuggestions { get; init; } = [];
    public DateTime UpdatedAtUtc { get; init; } = DateTime.UtcNow;
}

public sealed class ConversationQuestion
{
    public string Question { get; init; } = string.Empty;
    public string Status { get; init; } = "Pending";
    public DateTime DetectedAtUtc { get; init; } = DateTime.UtcNow;
}

public sealed class ConversationCommitment
{
    public string Promise { get; init; } = string.Empty;
    public string? Timeframe { get; init; }
    public string Status { get; init; } = "Open";
    public DateTime CreatedAtUtc { get; init; } = DateTime.UtcNow;
}

public sealed class ConversationHealth
{
    public string RiskLevel { get; init; } = "Low";
    public int PendingItems { get; init; }
    public int OpenQuestions { get; init; }
    public TimeSpan ResponseDelay { get; init; }
    public string Summary { get; init; } = string.Empty;
}

public sealed class ConversationFollowUpSuggestion
{
    public string SuggestionType { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
}

public sealed class ConversationStateUpdateResult
{
    public ConversationStateSnapshot State { get; init; } = new();
    public IReadOnlyList<(string Stage, string Summary)> TimelineEvents { get; init; } = [];
}

public sealed class ConversationPromptDebugSnapshot
{
    public string AnalysisSystemPrompt { get; init; } = string.Empty;
    public string AnalysisUserPrompt { get; init; } = string.Empty;
    public string ReplySystemPrompt { get; init; } = string.Empty;
    public string ReplyUserPrompt { get; init; } = string.Empty;
    public string MessagesSnapshot { get; init; } = string.Empty;
    public string MemorySnapshot { get; init; } = string.Empty;
    public string ActionItemsSnapshot { get; init; } = string.Empty;
    public string StateSnapshot { get; init; } = string.Empty;
    public int TotalPromptChars { get; init; }
    public DateTime CapturedAtUtc { get; init; } = DateTime.UtcNow;
}

public sealed class ReplyQualityEvaluation
{
    public bool IsAcceptable { get; init; }
    public string RejectionReason { get; init; } = string.Empty;
    public double ConfidencePenalty { get; init; }
}

public sealed class ConversationReplyAnalyticsSummary
{
    public int TotalGenerated { get; init; }
    public int TotalApproved { get; init; }
    public int TotalEdited { get; init; }
    public int TotalRejected { get; init; }
    public int TotalDuplicates { get; init; }
    public double ApprovalRate { get; init; }
    public double EditRate { get; init; }
    public double RejectRate { get; init; }
    public double DuplicateRate { get; init; }
}

public sealed class ConversationAutomationSuggestion
{
    public string Title { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public string TriggerHint { get; init; } = string.Empty;
    public double Confidence { get; init; }
}

public sealed class AnalyzePipelineTrace
{
    public string Capture { get; set; } = "SKIPPED";
    public string Parse { get; set; } = "SKIPPED";
    public string Context { get; set; } = "SKIPPED";
    public string GptRequest { get; set; } = "SKIPPED";
    public string GptResponse { get; set; } = "SKIPPED";
    public string ReplyValidation { get; set; } = "SKIPPED";
    public string UiAssignment { get; set; } = "SKIPPED";
    public string FailureReason { get; set; } = string.Empty;
    public string LatestMessage { get; set; } = string.Empty;
    public int MessageCount { get; set; }
    public int HistoryCount { get; set; }
    public int PromptLength { get; set; }
    public bool RequestSent { get; set; }
    public int ResponseLength { get; set; }
    public string ResponsePreview { get; set; } = string.Empty;
    public int DraftLength { get; set; }
    public string DraftPreview { get; set; } = string.Empty;

    public string ToDisplay() =>
        $"Capture: {Capture}\n" +
        $"Parse: {Parse}\n" +
        $"Context: {Context}\n" +
        $"GPT Request: {GptRequest}\n" +
        $"GPT Response: {GptResponse}\n" +
        $"Reply Validation: {ReplyValidation}\n" +
        $"UI Assignment: {UiAssignment}\n" +
        (string.IsNullOrWhiteSpace(FailureReason) ? string.Empty : $"Failure: {FailureReason}\n") +
        $"LatestMessage: {(string.IsNullOrWhiteSpace(LatestMessage) ? "(empty)" : Truncate(LatestMessage, 80))}\n" +
        $"MessageCount: {MessageCount} | HistoryCount: {HistoryCount}\n" +
        $"PromptLength: {PromptLength} | RequestSent: {RequestSent}\n" +
        $"ResponseLength: {ResponseLength} | Preview: {ResponsePreview}\n" +
        (DraftLength > 0 ? $"DraftLength: {DraftLength} | DraftPreview: {DraftPreview}" : string.Empty);

    public string ToSummaryLine() =>
        $"Capture: {Capture} | Parse: {Parse} | Context: {Context} | " +
        $"GPT Request: {GptRequest} | GPT Response: {GptResponse} | " +
        $"Reply Validation: {ReplyValidation} | UI Assignment: {UiAssignment}" +
        (string.IsNullOrWhiteSpace(FailureReason) ? string.Empty : $" — {FailureReason}");

    private static string Truncate(string s, int max) =>
        s.Length <= max ? s : s[..max] + "...";
}

public sealed class ConversationIntelligenceBundle
{
    public IntelligenceConversationContext Context { get; init; } = new();
    public ConversationAnalysisResult Analysis { get; init; } = new();
    public SuggestedReply Reply { get; init; } = new();
    public IReadOnlyList<ExtractedConversationAction> Actions { get; init; } = [];
    public IReadOnlyList<ConversationAutomationSuggestion> AutomationSuggestions { get; init; } = [];
    public ConversationPromptDebugSnapshot? PromptDebug { get; init; }
    public ConversationStateSnapshot State { get; init; } = new();
    public IReadOnlyList<ConversationFollowUpSuggestion> FollowUpSuggestions { get; init; } = [];
    public ConversationAiDiagnostics Diagnostics { get; init; } = new();
    public AnalyzePipelineTrace PipelineTrace { get; init; } = new();
}

public sealed class ContextExtractionRecord
{
    public DateTime RecordedAtUtc { get; init; } = DateTime.UtcNow;
    public string ChatName { get; init; } = string.Empty;
    public string ExpectedLatestMessage { get; init; } = string.Empty;
    public string ExtractedLatestMessage { get; init; } = string.Empty;
    public bool LatestMessageMatch { get; init; }
    public string ExpectedSender { get; init; } = string.Empty;
    public string ExtractedSender { get; init; } = string.Empty;
    public bool SenderMatch { get; init; }
    public bool ChatIdentified { get; init; }
    public bool HistoryAvailable { get; init; }
    public string Source { get; init; } = "LiveWhatsApp";
}

public sealed class IntentClassificationRecord
{
    public DateTime RecordedAtUtc { get; init; } = DateTime.UtcNow;
    public string Message { get; init; } = string.Empty;
    public string ClassifiedIntent { get; init; } = string.Empty;
    public string? ExpectedIntent { get; init; }
    public double Confidence { get; init; }
    public bool IsMatch { get; init; }
    public string Source { get; init; } = string.Empty;
    public string? UserCorrection { get; init; }
}

public sealed class ReplyRelevanceResult
{
    public bool IsRelevant { get; init; }
    public double Score { get; init; }
    public bool IsGeneric { get; init; }
    public string Reason { get; init; } = string.Empty;
    public bool ReferencesTopic { get; init; }
    public bool ReferencesRequest { get; init; }
    public bool ReferencesQuestion { get; init; }
    public bool ReferencesCommitment { get; init; }
}

public sealed class ConversationCertificationMetrics
{
    public int SampleCount { get; init; }
    public double ContextAccuracyPercent { get; init; }
    public double SenderAccuracyPercent { get; init; }
    public double ChatAccuracyPercent { get; init; }
    public double HistoryAvailabilityPercent { get; init; }
    public double IntentAccuracyPercent { get; init; }
    public double ReplyRelevancePercent { get; init; }
    public double GenericReplyRatePercent { get; init; }
    public int GenericReplyCount { get; init; }
    public double CommitmentRecallPercent { get; init; }
    public double FollowUpAccuracyPercent { get; init; }
    public double ApprovalRatePercent { get; init; }
    public double EditRatePercent { get; init; }
    public double RejectRatePercent { get; init; }
    public int FollowUpRunCount { get; init; }
}

public sealed class ConversationCertificationReport
{
    public DateTime GeneratedAtUtc { get; init; } = DateTime.UtcNow;
    public int LiveAnalyzeRunCount { get; init; }
    public int ScenarioCount { get; init; }
    public ConversationCertificationMetrics LiveMetrics { get; init; } = new();
    public ConversationCertificationMetrics ScenarioMetrics { get; init; } = new();
    public bool LivePhaseGatePassed { get; init; }
    public string ScorecardText { get; init; } = string.Empty;
    public IReadOnlyList<string> GateFailures { get; init; } = [];
}

public sealed class ConversationCertificationScenario
{
    public string Id { get; init; } = string.Empty;
    public string Category { get; init; } = string.Empty;
    public string InputMessage { get; init; } = string.Empty;
    public string ExpectedIntent { get; init; } = string.Empty;
    public string ExpectedTopic { get; init; } = string.Empty;
    public string ValidReplyExample { get; init; } = string.Empty;
    public string InvalidReplyExample { get; init; } = string.Empty;
    public IReadOnlyList<string> ReplyMustContain { get; init; } = [];
    public string? PriorCommitment { get; init; }
    public string? PriorTopic { get; init; }
}
