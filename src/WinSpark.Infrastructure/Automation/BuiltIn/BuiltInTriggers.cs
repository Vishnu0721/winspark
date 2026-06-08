using WinSpark.Domain.Constants;
using WinSpark.Domain.Entities;
using WinSpark.Domain.Enums;
using WinSpark.Domain.Interfaces.Automation;
using WinSpark.Domain.Models;
using WinSpark.Domain.Models.Automation;

namespace WinSpark.Infrastructure.Automation.BuiltIn;

internal abstract class TriggerBase(string typeId, string displayName, string busEventType) : IAutomationTrigger
{
    public string TypeId => typeId;
    public string DisplayName => displayName;
    public string Category => "Window & Process";
    public AutomationComponentDescriptor Descriptor => new()
    {
        TypeId = typeId,
        DisplayName = displayName,
        Category = Category,
        Description = $"Fires when {displayName.ToLowerInvariant()}."
    };

    public bool Matches(BusEvent busEvent, AutomationTriggerDefinition definition)
    {
        if (!string.Equals(definition.TypeId, TypeId, StringComparison.OrdinalIgnoreCase))
            return false;

        return string.Equals(busEvent.EventType, busEventType, StringComparison.OrdinalIgnoreCase);
    }
}

internal sealed class WindowOpenedTrigger : TriggerBase
{
    public WindowOpenedTrigger() : base(AutomationTypeIds.TriggerWindowOpened, "Window Opened", BusEventTypes.WindowOpened) { }
}

internal sealed class WindowClosedTrigger : TriggerBase
{
    public WindowClosedTrigger() : base(AutomationTypeIds.TriggerWindowClosed, "Window Closed", BusEventTypes.WindowClosed) { }
}

internal sealed class WindowActivatedTrigger : TriggerBase
{
    public WindowActivatedTrigger() : base(AutomationTypeIds.TriggerWindowActivated, "Window Activated", BusEventTypes.WindowActivated) { }
}

internal sealed class WindowTitleChangedTrigger : TriggerBase
{
    public WindowTitleChangedTrigger() : base(AutomationTypeIds.TriggerWindowTitleChanged, "Window Title Changed", BusEventTypes.WindowTitleChanged) { }
}

internal sealed class ProcessStartedTrigger : TriggerBase
{
    public ProcessStartedTrigger() : base(AutomationTypeIds.TriggerProcessStarted, "Process Started", BusEventTypes.ProcessStarted) { }
}

internal sealed class ProcessExitedTrigger : TriggerBase
{
    public ProcessExitedTrigger() : base(AutomationTypeIds.TriggerProcessExited, "Process Exited", BusEventTypes.ProcessExited) { }
}

internal sealed class NotificationReceivedTrigger : IAutomationTrigger
{
    public string TypeId => AutomationTypeIds.TriggerNotificationReceived;
    public string DisplayName => "Notification Received";
    public string Category => "Notifications";
    public AutomationComponentDescriptor Descriptor => new()
    {
        TypeId = TypeId,
        DisplayName = DisplayName,
        Category = Category,
        Description = "Fires when a Windows notification is captured."
    };

    public bool Matches(BusEvent busEvent, AutomationTriggerDefinition definition)
    {
        return string.Equals(definition.TypeId, TypeId, StringComparison.OrdinalIgnoreCase)
               && string.Equals(busEvent.EventType, BusEventTypes.NotificationReceived, StringComparison.OrdinalIgnoreCase);
    }
}
