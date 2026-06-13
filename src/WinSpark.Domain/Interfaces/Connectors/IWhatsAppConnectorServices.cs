using WinSpark.Domain.Models.Connectors;

namespace WinSpark.Domain.Interfaces.Connectors;

public interface IWhatsAppReadStrategy
{
    Task<WhatsAppReadResult> ReadMessagesAsync(long windowHandle, CancellationToken cancellationToken = default);
    Task<WhatsAppReadResult> FindInputAsync(long windowHandle, CancellationToken cancellationToken = default);
    Task<WhatsAppReadResult> ReadUnreadCountAsync(long windowHandle, CancellationToken cancellationToken = default);
    Task RecordStrategyOutcomeAsync(string strategy, bool success, CancellationToken cancellationToken = default);
}

public interface INotificationMonitorConnector
{
    IReadOnlyList<CapturedAppNotification> GetWhatsAppNotifications(int limit = 20);
    Task<IReadOnlyList<CapturedAppNotification>> GetWhatsAppNotificationsAsync(int limit = 20, CancellationToken cancellationToken = default);
    int EstimateWhatsAppUnread();
    string? GetLatestWhatsAppPreview();
}

public interface IWhatsAppConnectorAnalytics
{
    Task RecordOperationAsync(string operation, bool success, string? strategy = null, CancellationToken cancellationToken = default);
    Task RecordOperationWithEvidenceAsync(CapabilityEvidence evidence, string? strategy = null, CancellationToken cancellationToken = default);
    Task<WhatsAppConnectorAnalyticsReport> GetReportAsync(CancellationToken cancellationToken = default);
}

public interface IWhatsAppConnectorSandbox
{
    Task<ChatPrerequisiteResult> CheckPrerequisitesAsync(CancellationToken cancellationToken = default);
    Task<WhatsAppSandboxResult> ReadMessagesAsync(CancellationToken cancellationToken = default);
    Task<WhatsAppSandboxResult> FindInputAsync(CancellationToken cancellationToken = default);
    Task<WhatsAppSandboxResult> InsertTextAsync(string text, CancellationToken cancellationToken = default);
    Task<WhatsAppSandboxResult> SendInsertedMessageAsync(CancellationToken cancellationToken = default);
    Task<WhatsAppSandboxResult> VerifyMessageAsync(string text, CancellationToken cancellationToken = default);
    Task<WhatsAppSandboxResult> CaptureFingerprintAsync(CancellationToken cancellationToken = default);
    Task<WhatsAppSandboxResult> ValidateFingerprintAsync(CancellationToken cancellationToken = default);
    Task<WhatsAppSandboxResult> RecordEvidenceAsync(string runId, CancellationToken cancellationToken = default);
}
