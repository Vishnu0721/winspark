using WinSpark.Domain.Enums;

namespace WinSpark.Domain.Entities;

public sealed class EventEntity
{
    public long Id { get; set; }
    public EventTypeKind EventType { get; set; }
    public string ProcessName { get; set; } = string.Empty;
    public int ProcessId { get; set; }
    public long WindowHandle { get; set; }
    public string WindowTitle { get; set; } = string.Empty;
    public string Details { get; set; } = string.Empty;
    public DateTime OccurredAtUtc { get; set; }
}
