using WinSpark.Domain.Constants;
using WinSpark.Domain.Models;

namespace WinSpark.Infrastructure.Automation;

internal static class BusEventTriggerMapper
{
    public static string? MapToTriggerTypeId(BusEvent busEvent) => busEvent.EventType switch
    {
        BusEventTypes.WindowOpened => AutomationTypeIds.TriggerWindowOpened,
        BusEventTypes.WindowClosed => AutomationTypeIds.TriggerWindowClosed,
        BusEventTypes.WindowActivated => AutomationTypeIds.TriggerWindowActivated,
        BusEventTypes.WindowTitleChanged => AutomationTypeIds.TriggerWindowTitleChanged,
        BusEventTypes.ProcessStarted => AutomationTypeIds.TriggerProcessStarted,
        BusEventTypes.ProcessExited => AutomationTypeIds.TriggerProcessExited,
        BusEventTypes.NotificationReceived => AutomationTypeIds.TriggerNotificationReceived,
        _ => null
    };
}
