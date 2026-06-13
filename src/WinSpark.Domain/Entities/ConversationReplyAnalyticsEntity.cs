namespace WinSpark.Domain.Entities;

public sealed class ConversationReplyAnalyticsEntity
{
    public long Id { get; init; }
    public string EventId { get; init; } = Guid.NewGuid().ToString("N");
    public string ChatName { get; init; } = string.Empty;
    public string EventType { get; init; } = string.Empty;
    public string? OriginalReply { get; init; }
    public string? FinalReply { get; init; }
    public string? LatestMessage { get; init; }
    public string? Intent { get; init; }
    public bool IsDuplicate { get; init; }
    public DateTime RecordedAtUtc { get; init; } = DateTime.UtcNow;
}

public static class ConversationReplyAnalyticsEventType
{
    public const string Generated = "Generated";
    public const string Approved = "Approved";
    public const string Edited = "Edited";
    public const string Rejected = "Rejected";
    public const string Duplicate = "Duplicate";
}
