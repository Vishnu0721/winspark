namespace WinSpark.Domain.Constants;

public static class AutomationTypeIds
{
    // Triggers
    public const string TriggerWindowOpened = "trigger.window.opened";
    public const string TriggerWindowClosed = "trigger.window.closed";
    public const string TriggerWindowActivated = "trigger.window.activated";
    public const string TriggerWindowTitleChanged = "trigger.window.title_changed";
    public const string TriggerProcessStarted = "trigger.process.started";
    public const string TriggerProcessExited = "trigger.process.exited";
    public const string TriggerNotificationReceived = "trigger.notification.received";

    // Conditions
    public const string ConditionAlways = "condition.always";
    public const string ConditionProcessNameEquals = "condition.process.name_equals";
    public const string ConditionProcessNameContains = "condition.process.name_contains";
    public const string ConditionWindowTitleContains = "condition.window.title_contains";
    public const string ConditionWindowTitleEquals = "condition.window.title_equals";

    // Actions
    public const string ActionLogEvent = "action.log";
    public const string ActionShowNotification = "action.show_notification";
    public const string ActionExecuteRule = "action.execute_rule";
    public const string ActionBringToFront = "action.window.bring_to_front";
    public const string ActionActivateWindow = "action.window.activate";
    public const string ActionMinimizeWindow = "action.window.minimize";
    public const string ActionMaximizeWindow = "action.window.maximize";
    public const string ActionRestoreWindow = "action.window.restore";
    public const string ActionCloseWindow = "action.window.close";
    public const string ActionInjectText = "action.text.inject";
    public const string ActionConnectorSend = "action.connector.send";
}

public static class BusEventTypes
{
    public const string WindowOpened = "window.opened";
    public const string WindowClosed = "window.closed";
    public const string WindowActivated = "window.activated";
    public const string WindowTitleChanged = "window.title_changed";
    public const string ProcessStarted = "process.started";
    public const string ProcessExited = "process.exited";
    public const string NotificationReceived = "notification.received";
    public const string RuleExecuted = "automation.rule_executed";
    public const string ActionExecuted = "automation.action_executed";
}
