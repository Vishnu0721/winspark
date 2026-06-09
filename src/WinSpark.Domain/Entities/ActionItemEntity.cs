namespace WinSpark.Domain.Entities;

public sealed class ActionItemEntity
{
    public long Id { get; init; }
    public string ActionItemId { get; init; } = string.Empty;
    public string AgentId { get; init; } = string.Empty;
    public string SourceConversation { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public string ActionType { get; init; } = string.Empty;
    public DateTime? DeadlineUtc { get; init; }
    public bool RequiresApproval { get; init; } = true;
    public bool IsCompleted { get; init; }
    public DateTime ExtractedAtUtc { get; init; } = DateTime.UtcNow;
}
