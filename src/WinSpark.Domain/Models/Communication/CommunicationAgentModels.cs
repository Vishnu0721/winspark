using WinSpark.Domain.Models.Agents;
using WinSpark.Domain.Models.AI;

namespace WinSpark.Domain.Models.Communication;

public sealed class ConversationContext
{
    public string ContextId { get; init; } = Guid.NewGuid().ToString("N");
    public string AgentId { get; init; } = string.Empty;
    public string Platform { get; init; } = string.Empty;
    public string ProcessName { get; init; } = string.Empty;
    public string WindowTitle { get; init; } = string.Empty;
    public string ConversationTitle { get; init; } = string.Empty;
    public string ConversationType { get; init; } = string.Empty;
    public bool IsActive { get; init; }
    public int UnreadCount { get; init; }
    public IReadOnlyDictionary<string, string> Properties { get; init; } = new Dictionary<string, string>();
    public string Summary { get; init; } = string.Empty;
    public DateTime CapturedAtUtc { get; init; } = DateTime.UtcNow;
}

public sealed class MessageContext
{
    public string MessageId { get; init; } = Guid.NewGuid().ToString("N");
    public string ConversationId { get; init; } = string.Empty;
    public string Sender { get; init; } = string.Empty;
    public string Subject { get; init; } = string.Empty;
    public string Preview { get; init; } = string.Empty;
    public string Channel { get; init; } = string.Empty;
    public bool IsUnread { get; init; }
    public bool IsMention { get; init; }
    public bool IsHighPriority { get; init; }
    public DateTime? ReceivedAtUtc { get; init; }
}

public sealed class CommunicationInsights
{
    public string AgentId { get; init; } = string.Empty;
    public int UnreadMessageCount { get; init; }
    public int MentionCount { get; init; }
    public int HighPriorityCount { get; init; }
    public int UpcomingMeetingCount { get; init; }
    public double PriorityScore { get; init; }
    public IReadOnlyList<string> Highlights { get; init; } = [];
    public IReadOnlyList<AgentRecommendation> Recommendations { get; init; } = [];
    public DateTime GeneratedAtUtc { get; init; } = DateTime.UtcNow;
}

public sealed class ConversationSummary
{
    public string SummaryId { get; init; } = Guid.NewGuid().ToString("N");
    public string AgentId { get; init; } = string.Empty;
    public string ConversationTitle { get; init; } = string.Empty;
    public string Platform { get; init; } = string.Empty;
    public string Summary { get; init; } = string.Empty;
    public double PriorityScore { get; init; }
    public IReadOnlyList<string> ActionItems { get; init; } = [];
    public IReadOnlyList<string> FollowUps { get; init; } = [];
    public IReadOnlyList<string> Risks { get; init; } = [];
    public DateTime GeneratedAtUtc { get; init; } = DateTime.UtcNow;
}

public sealed class MeetingInsight
{
    public string InsightId { get; init; } = Guid.NewGuid().ToString("N");
    public string AgentId { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public string Platform { get; init; } = string.Empty;
    public DateTime? ScheduledAtUtc { get; init; }
    public string Status { get; init; } = string.Empty;
    public string InsightType { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public double Confidence { get; init; }
    public DateTime GeneratedAtUtc { get; init; } = DateTime.UtcNow;
}

public sealed class ExtractedActionItem
{
    public string ActionItemId { get; init; } = Guid.NewGuid().ToString("N");
    public string AgentId { get; init; } = string.Empty;
    public string SourceConversation { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public string ActionType { get; init; } = string.Empty;
    public DateTime? DeadlineUtc { get; init; }
    public bool RequiresApproval { get; init; } = true;
    public DateTime ExtractedAtUtc { get; init; } = DateTime.UtcNow;
}

public sealed class DraftResponse
{
    public string ResponseId { get; init; } = Guid.NewGuid().ToString("N");
    public string AgentId { get; init; } = string.Empty;
    public string ConversationTitle { get; init; } = string.Empty;
    public string Subject { get; init; } = string.Empty;
    public string Body { get; init; } = string.Empty;
    public string Tone { get; init; } = "Professional";
    public bool RequiresUserApproval { get; init; } = true;
    public DateTime GeneratedAtUtc { get; init; } = DateTime.UtcNow;
}

public sealed class CommunicationRecommendation
{
    public string RecommendationId { get; init; } = Guid.NewGuid().ToString("N");
    public string AgentId { get; init; } = string.Empty;
    public string Category { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public double Confidence { get; init; }
    public bool RequiresUserApproval { get; init; } = true;
    public DateTime GeneratedAtUtc { get; init; } = DateTime.UtcNow;
}

public sealed class WhatsAppDetectionSnapshot
{
    public bool IsInstalled { get; init; }
    public bool IsRunning { get; init; }
    public string InstallSource { get; init; } = string.Empty;
    public string? ExecutablePath { get; init; }
    public int ProcessCount { get; init; }
    public string? MainWindowTitle { get; init; }
    public bool HasConversationList { get; init; }
    public bool HasChatWindow { get; init; }
    public bool HasMessageInput { get; init; }
    public bool HasSendButton { get; init; }
    public IReadOnlyDictionary<string, object> DetectionPaths { get; init; } = new Dictionary<string, object>();
}

public sealed class OutlookAccessibilitySnapshot
{
    public bool HasInbox { get; init; }
    public bool HasMessageList { get; init; }
    public bool HasSelectedEmail { get; init; }
    public string? Subject { get; init; }
    public string? Sender { get; init; }
    public bool HasMeetingInvites { get; init; }
    public int UnreadCount { get; init; }
    public IReadOnlyDictionary<string, object> AccessibleElements { get; init; } = new Dictionary<string, object>();
}
