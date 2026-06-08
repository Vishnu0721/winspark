namespace WinSpark.Domain.Constants;

public static class WinSparkConstants
{
    public const string ApplicationName = "winSpark";
    public const string DatabaseFileName = "winspark.db";
    public const string LogFileName = "winspark-.log";

    public const int DefaultDiscoveryIntervalMs = 2000;
    public const int MaxControlTreeDepth = 8;
    public const int MaxControlsPerWindow = 500;
    public const int RecentEventsCapacity = 500;
    public const int MaxRuleExecutionDepth = 8;
    public const int MaxSeenNotificationIds = 10_000;
    public const int SnapshotPersistIntervalSeconds = 60;
    public const int DefaultRetentionDays = 30;
    public const int EventBusHandlerTimeoutMs = 5000;
    public const int EventBusSlowHandlerThresholdMs = 1000;
    public const int SchemaVersion = 2;
    public const string SettingsRetentionDays = "retention.days";
    public const string SettingsSafetyRequireDangerousConfirm = "safety.require_dangerous_confirm";
    public const string SettingsSafetyAllowlistedActions = "safety.allowlisted_actions";
}
