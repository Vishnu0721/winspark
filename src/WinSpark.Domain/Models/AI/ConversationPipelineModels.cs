namespace WinSpark.Domain.Models.AI;

public enum MessageSender
{
    Contact,
    Us
}

public enum CommitmentStatus
{
    Open,
    Completed
}

public sealed class WhatsAppMessage
{
    public string Text { get; init; } = string.Empty;
    public MessageSender Sender { get; init; }
    public DateTime Timestamp { get; init; } = DateTime.Now;
    public bool IsQuestion { get; init; }
}

public sealed class TrackedCommitment
{
    public string Promise { get; init; } = string.Empty;
    public DateTime CreatedAt { get; init; } = DateTime.UtcNow;
    public CommitmentStatus Status { get; set; } = CommitmentStatus.Open;
    public string ChatId { get; init; } = string.Empty;
}

public sealed class ConversationThreadState
{
    public string ChatId { get; init; } = string.Empty;
    public IReadOnlyList<WhatsAppMessage> Messages { get; init; } = [];
    public DateTime LastUpdated { get; init; } = DateTime.UtcNow;
    public int OpenQuestions { get; init; }
    public int PendingItems { get; init; }
    public int ResponseDelayMinutes { get; init; }
    public string RiskLevel { get; init; } = "Low";
    public string ActiveTopic { get; init; } = "General";
    public IReadOnlyList<string> AnsweredQuestions { get; init; } = [];
    public IReadOnlyList<TrackedCommitment> Commitments { get; init; } = [];
    public string LatestContactMessage { get; init; } = string.Empty;
}

public sealed class WhatsAppMonitorResult
{
    public string ChatId { get; init; } = string.Empty;
    public IReadOnlyList<WhatsAppMessage> Messages { get; init; } = [];
    public WhatsAppMessage? LatestContactMessage { get; init; }
    public ConversationThreadState State { get; init; } = new();
    public string ActiveTopic { get; init; } = "General";
    public IReadOnlyList<string> PendingQuestions { get; init; } = [];
    public bool IsFollowUp { get; init; }
}
