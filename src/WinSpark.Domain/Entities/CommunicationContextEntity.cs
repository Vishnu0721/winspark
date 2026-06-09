namespace WinSpark.Domain.Entities;

public sealed class CommunicationContextEntity
{
    public long Id { get; init; }
    public string ContextId { get; init; } = string.Empty;
    public string AgentId { get; init; } = string.Empty;
    public string Platform { get; init; } = string.Empty;
    public string ProcessName { get; init; } = string.Empty;
    public string WindowTitle { get; init; } = string.Empty;
    public string ConversationTitle { get; init; } = string.Empty;
    public string ConversationType { get; init; } = string.Empty;
    public string Summary { get; init; } = string.Empty;
    public string PropertiesJson { get; init; } = "{}";
    public int UnreadCount { get; init; }
    public bool IsActive { get; init; }
    public DateTime CapturedAtUtc { get; init; } = DateTime.UtcNow;
}
