namespace WinSpark.Domain.Models.AI;

public sealed class DesktopContext
{
    public DateTime CapturedAtUtc { get; init; } = DateTime.UtcNow;
    public string ActiveApplication { get; init; } = string.Empty;
    public string ActiveWindowTitle { get; init; } = string.Empty;
    public string ActiveProcessName { get; init; } = string.Empty;
    public int OpenWindowCount { get; init; }
    public int RunningProcessCount { get; init; }
    public IReadOnlyList<ApplicationContextEntry> Applications { get; init; } = [];
    public IReadOnlyList<WindowContextEntry> Windows { get; init; } = [];
    public IReadOnlyList<EventContextEntry> RecentEvents { get; init; } = [];
    public IReadOnlyList<NotificationContextEntry> RecentNotifications { get; init; } = [];
    public IReadOnlyList<ControlContextEntry> NotableControls { get; init; } = [];
    public IReadOnlyList<string> AutomationHistory { get; init; } = [];
    public string Summary { get; init; } = string.Empty;
}

public sealed class ApplicationContextEntry
{
    public string ProcessName { get; init; } = string.Empty;
    public string FriendlyName { get; init; } = string.Empty;
    public int WindowCount { get; init; }
    public string Purpose { get; init; } = string.Empty;
}

public sealed class WindowContextEntry
{
    public string ProcessName { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public bool IsActive { get; init; }
    public string Page { get; init; } = string.Empty;
}

public sealed class EventContextEntry
{
    public string EventType { get; init; } = string.Empty;
    public string ProcessName { get; init; } = string.Empty;
    public string WindowTitle { get; init; } = string.Empty;
    public DateTime OccurredAtUtc { get; init; }
}

public sealed class NotificationContextEntry
{
    public string ApplicationName { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public string Body { get; init; } = string.Empty;
    public DateTime ReceivedAtUtc { get; init; }
}

public sealed class ControlContextEntry
{
    public string Name { get; init; } = string.Empty;
    public string ControlType { get; init; } = string.Empty;
    public string AutomationId { get; init; } = string.Empty;
}
