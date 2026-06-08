using WinSpark.Domain.Constants;
using WinSpark.Domain.Entities;
using WinSpark.Domain.Enums;
using WinSpark.Domain.Interfaces.EventBus;
using WinSpark.Domain.Models;

namespace WinSpark.Infrastructure.EventBus;

public static class EventBusPublisher
{
    public static BusEvent FromWindowEvent(EventEntity entity) => new()
    {
        Category = entity.EventType is EventTypeKind.ProcessStarted or EventTypeKind.ProcessExited
            ? BusEventCategory.Process
            : BusEventCategory.Window,
        EventType = MapEventType(entity.EventType),
        Payload = entity,
        Source = "EventMonitoringEngine",
        OccurredAtUtc = entity.OccurredAtUtc
    };

    private static string MapEventType(EventTypeKind kind) => kind switch
    {
        EventTypeKind.WindowOpened => BusEventTypes.WindowOpened,
        EventTypeKind.WindowClosed => BusEventTypes.WindowClosed,
        EventTypeKind.WindowActivated => BusEventTypes.WindowActivated,
        EventTypeKind.WindowTitleChanged => BusEventTypes.WindowTitleChanged,
        EventTypeKind.ProcessStarted => BusEventTypes.ProcessStarted,
        EventTypeKind.ProcessExited => BusEventTypes.ProcessExited,
        _ => kind.ToString()
    };
}
