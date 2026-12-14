using WinSpark.Domain.Models.Connectors;

namespace WinSpark.Domain.Interfaces.Connectors;

public interface IWhatsAppFetchApiClient
{
    Task<WhatsAppFetchApiResult> FetchAsync(string fetchUrl, string apiKey, CancellationToken cancellationToken);

    /// <summary>GET the webhook URL and confirm HTTP 2xx without requiring message body.</summary>
    Task<WebhookProbeResult> ProbeAsync(string fetchUrl, string apiKey, CancellationToken cancellationToken);
}

public interface IWhatsAppGroupSender
{
    Task<WhatsAppGroupBindingResolveResult> ResolveGroupBindingAsync(
        string groupName,
        int trustedClickScreenX = 0,
        int trustedClickScreenY = 0,
        CancellationToken cancellationToken = default,
        bool restoreWinSparkForeground = true);

    Task<WhatsAppGroupSendResult> SendToGroupAsync(
        string groupName,
        string messageText,
        CancellationToken cancellationToken = default);

    void ForgetGroupBinding(string groupName);

    /// <summary>Clears in-memory "chat already open" session state for one group (pause/resume).</summary>
    void ResetGroupSendSession(string groupName);

    void ResetRelaySendTarget();

    /// <summary>True when a sidebar/search binding is already cached for this group.</summary>
    bool HasCachedGroupBinding(string groupName);

    /// <summary>Recent chats for the picker (UIA grid first, OCR sidebar fallback).</summary>
    Task<IReadOnlyList<WhatsAppSidebarChatInfo>> ListPickableChatsAsync(
        CancellationToken cancellationToken = default);

    (long WinSparkHandle, long PreviousForeground) CaptureBriefCaptureForegroundState();

    void RestoreWinSparkAfterBriefCapture(long winSparkHandle, long previousForeground = 0);
}
