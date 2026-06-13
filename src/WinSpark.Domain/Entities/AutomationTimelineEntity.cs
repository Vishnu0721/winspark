namespace WinSpark.Domain.Entities;

public sealed class AutomationTimelineEntity
{
    public long Id { get; init; }
    public string EventId { get; init; } = Guid.NewGuid().ToString("N");
    public string? ExecutionId { get; init; }
    public long? RuleId { get; init; }
    public string Stage { get; init; } = string.Empty;
    public string Summary { get; init; } = string.Empty;
    public string? DetailsJson { get; init; }
    public DateTime OccurredAtUtc { get; init; } = DateTime.UtcNow;
}

public static class AutomationTimelineStage
{
    public const string Detected = "Detected";
    public const string Understood = "Understood";
    public const string Analyzed = "Analyzed";
    public const string RuleGenerated = "RuleGenerated";
    public const string Approved = "Approved";
    public const string Executed = "Executed";
    public const string Verified = "Verified";

    public const string Read = "Read";
    public const string FingerprintCaptured = "FingerprintCaptured";
    public const string MessageInserted = "MessageInserted";
    public const string MessageSent = "MessageSent";
    public const string VerificationStarted = "VerificationStarted";
    public const string VerificationPassed = "VerificationPassed";
    public const string VerificationFailed = "VerificationFailed";

    public const string ConversationDetected = "ConversationDetected";
    public const string IntentAnalyzed = "IntentAnalyzed";
    public const string DraftGenerated = "DraftGenerated";
    public const string DraftEdited = "DraftEdited";
    public const string DraftApproved = "DraftApproved";
    public const string ReplySent = "ReplySent";
    public const string ReplyVerified = "ReplyVerified";

    public const string TopicChanged = "TopicChanged";
    public const string QuestionDetected = "QuestionDetected";
    public const string QuestionAnswered = "QuestionAnswered";
    public const string CommitmentCreated = "CommitmentCreated";
    public const string CommitmentCompleted = "CommitmentCompleted";
    public const string FollowUpSuggested = "FollowUpSuggested";
}
