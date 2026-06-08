using WinSpark.Domain.Entities;
using WinSpark.Domain.Enums;
using WinSpark.Domain.Models;

namespace WinSpark.Domain.Models.Automation;

public sealed record AutomationContext
{
    public string Source { get; init; } = string.Empty;
    public BusEventCategory Category { get; init; }
    public string EventType { get; init; } = string.Empty;
    public DateTime OccurredAtUtc { get; init; } = DateTime.UtcNow;

    public EventEntity? WindowEvent { get; init; }
    public WindowInfo? Window { get; init; }
    public NotificationEntity? Notification { get; init; }
    public AutomationRuleDefinition? Rule { get; init; }
    public int ExecutionDepth { get; init; }
    public HashSet<long> VisitedRuleIds { get; init; } = [];

    public long WindowHandle => Window?.Handle ?? WindowEvent?.WindowHandle ?? 0;
    public string ProcessName => Window?.ProcessName ?? WindowEvent?.ProcessName ?? Notification?.ApplicationName ?? string.Empty;
    public string WindowTitle => Window?.Title ?? WindowEvent?.WindowTitle ?? Notification?.Title ?? string.Empty;
    public int ProcessId => Window?.ProcessId ?? WindowEvent?.ProcessId ?? 0;
}
