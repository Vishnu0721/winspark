using WinSpark.Domain.Enums;

namespace WinSpark.Domain.Models;

public sealed class BusEvent
{
    public string EventId { get; init; } = Guid.NewGuid().ToString("N");
    public BusEventCategory Category { get; init; }
    public string EventType { get; init; } = string.Empty;
    public object? Payload { get; init; }
    public DateTime OccurredAtUtc { get; init; } = DateTime.UtcNow;
    public string Source { get; init; } = string.Empty;
}
