using WinSpark.Domain.Interfaces.Connectors;
using WinSpark.Domain.Models;
using WinSpark.Domain.Models.Connectors;

namespace WinSpark.Infrastructure.Connectors.WhatsApp;

public sealed class UnreadBadgeDetector : IUnreadBadgeDetector
{
    private readonly IWhatsAppSidebarScanner _sidebarScanner;

    public UnreadBadgeDetector(IWhatsAppSidebarScanner sidebarScanner)
    {
        _sidebarScanner = sidebarScanner;
    }

    public async Task<UnreadBadgeDetectionResult> DetectAsync(WindowInfo window, CancellationToken cancellationToken = default)
    {
        var scan = await _sidebarScanner.ScanAsync(window.Handle, requireForegroundCapture: false, cancellationToken)
            .ConfigureAwait(false);
        var totalMessages = scan.Chats.Count > 0
            ? scan.Chats.Sum(c => c.UnreadCount)
            : scan.UnreadChatCount;

        return new UnreadBadgeDetectionResult
        {
            UnreadCount = totalMessages,
            UnreadChatCount = scan.UnreadChatCount,
            UnreadChats = scan.Chats,
            UnreadConfidence = scan.Success ? 75 : 0,
            Source = scan.Source,
            RawText = scan.RawOcrText
        };
    }
}
