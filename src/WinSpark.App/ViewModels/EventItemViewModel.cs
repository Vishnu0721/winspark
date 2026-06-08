using WinSpark.Domain.Entities;
using WinSpark.Domain.Enums;

namespace WinSpark.App.ViewModels;

public sealed class EventItemViewModel
{
    public long Id { get; }
    public EventTypeKind EventType { get; }
    public string ProcessName { get; }
    public int ProcessId { get; }
    public long WindowHandle { get; }
    public string WindowTitle { get; }
    public string Details { get; }
    public DateTime OccurredAtUtc { get; }

    public string EventTypeDisplay => EventType.ToString();
    public string TimeDisplay => OccurredAtUtc.ToLocalTime().ToString("HH:mm:ss.fff");
    public string Summary => string.IsNullOrWhiteSpace(Details)
        ? $"{EventTypeDisplay} — {ProcessName}"
        : $"{EventTypeDisplay} — {ProcessName}: {Details}";

    public EventItemViewModel(EventEntity entity)
    {
        Id = entity.Id;
        EventType = entity.EventType;
        ProcessName = entity.ProcessName;
        ProcessId = entity.ProcessId;
        WindowHandle = entity.WindowHandle;
        WindowTitle = entity.WindowTitle;
        Details = entity.Details;
        OccurredAtUtc = entity.OccurredAtUtc;
    }
}
