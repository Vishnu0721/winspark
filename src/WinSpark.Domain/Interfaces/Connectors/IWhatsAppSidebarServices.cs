using WinSpark.Domain.Models.Connectors;

namespace WinSpark.Domain.Interfaces.Connectors;

public interface IWhatsAppSidebarScanner
{
    long ResolveWhatsAppHandle(long? preferredHandle = null);

    int EstimateUnreadFromNotifications();

    void InvalidateCache(long? handle = null);

    Task<WhatsAppSidebarScanResult> ScanAsync(
        long? windowHandle = null,
        bool requireForegroundCapture = false,
        CancellationToken cancellationToken = default);
}

public interface IWhatsAppChatSwitcher
{
    Task<WhatsAppChatSwitchResult> SwitchToChatAsync(
        string chatName,
        long? windowHandle = null,
        WhatsAppChatSwitchOptions? options = null,
        CancellationToken cancellationToken = default);
}
