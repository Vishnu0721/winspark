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
    public const int SchemaVersion = 17;
    public const string SettingsWhatsAppFetchRelayEnabled = "whatsapp.fetch_relay.enabled";
    public const string SettingsWhatsAppUserApprovedSendTest = "connectors.whatsapp.user_approved_send_test";
    public const string SettingsRetentionDays = "retention.days";
    public const string SettingsSafetyRequireDangerousConfirm = "safety.require_dangerous_confirm";
    public const string SettingsSafetyAllowlistedActions = "safety.allowlisted_actions";

    public const string SettingsAiEnabled = "ai.enabled";
    public const string SettingsAiActiveProvider = "ai.active_provider";
    public const string SettingsAiDefaultModel = "ai.default_model";
    public const string SettingsAiMaxTokens = "ai.max_tokens";
    public const string SettingsAiAllowSensitiveData = "ai.allow_sensitive_data";
    public const string SettingsAiRateLimitPerMinute = "ai.rate_limit_per_minute";
    public const string SettingsAiTemperature = "ai.temperature";
    public const string SettingsWhatsAppDeepContextAccess = "communication.whatsapp.deep_context";
    public const string SettingsUiTheme = "ui.theme";
    public const string SettingsShowTechnicalProcessDetails = "ui.show_technical_process_details";
    public const string WhatsAppConnectorId = "whatsapp";
    public const string OutlookConnectorId = "outlook";
    public const string BrowserConnectorId = "browser";

    public const int DefaultAiMaxTokens = 4096;
    public const int DefaultAiRateLimitPerMinute = 60;
    public const string DefaultAiSessionId = "default";

    /// <summary>Client/demo focus: automation rules still run but do not raise Windows toasts.</summary>
    public const bool SuppressAutomationToastNotifications = true;
}
