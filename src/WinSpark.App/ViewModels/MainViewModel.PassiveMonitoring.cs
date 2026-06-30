using System.Windows.Threading;
using Microsoft.Extensions.Logging;

namespace WinSpark.App.ViewModels;

public partial class MainViewModel
{
    private DispatcherTimer? _passiveMonitorTimer;
    private DateTime _lastPassiveMonitorUtc = DateTime.MinValue;
    private DateTime _lastAutoCaptureUtc = DateTime.MinValue;
    private string _lastAutoCaptureChatId = string.Empty;
    private static readonly TimeSpan PassiveMonitorInterval = TimeSpan.FromSeconds(40);
    private static readonly TimeSpan AutoCaptureCooldown = TimeSpan.FromSeconds(25);

    private void InitializePassiveMonitoring()
    {
        _passiveMonitorTimer = new DispatcherTimer
        {
            Interval = PassiveMonitorInterval
        };
        _passiveMonitorTimer.Tick += (_, _) => _ = RunPassiveMonitorTickAsync();
        _passiveMonitorTimer.Start();
    }

    private void StopPassiveMonitoringTimer()
    {
        _passiveMonitorTimer?.Stop();
        _passiveMonitorTimer = null;
    }

    private async Task RunPassiveMonitorTickAsync()
    {
        if (IsWhatsAppFetchRelayEnabled)
            return;

        if (DateTime.UtcNow - _lastPassiveMonitorUtc < TimeSpan.FromSeconds(25))
            return;

        _lastPassiveMonitorUtc = DateTime.UtcNow;

        try
        {
            if (!IsWhatsAppProcessRunning())
                return;

            await EnsureWhatsAppDiscoveryAsync();
            await RefreshWhatsAppUnreadUiAsync(requireForegroundCapture: false);

            if (SelectedAppIsWhatsApp)
                await TryAutoCaptureWhatsAppAsync();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Passive monitor tick failed");
        }
    }

    internal async Task TryAutoCaptureWhatsAppAsync()
    {
        if (!WhatsappDeepContextEnabled || IsAnalyzingWhatsAppConversation)
            return;

        if (ShouldSuppressWhatsAppActivityHandling() || IsWhatsAppForegroundScanActive)
            return;

        var chatId = GetCurrentWhatsAppChatId();
        if (string.IsNullOrWhiteSpace(chatId) ||
            chatId.Equals("WhatsApp", StringComparison.OrdinalIgnoreCase))
            return;

        if (IsChatAwaitingSenderReply(chatId))
            return;

        if (DateTime.UtcNow - _lastAutoCaptureUtc < AutoCaptureCooldown &&
            string.Equals(_lastAutoCaptureChatId, chatId, StringComparison.OrdinalIgnoreCase))
            return;

        try
        {
            await AnalyzeWhatsAppConversationCoreAsync(chatId, respectAwaitingSender: true);
            _lastAutoCaptureUtc = DateTime.UtcNow;
            _lastAutoCaptureChatId = chatId;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Auto WhatsApp capture skipped for {ChatId}", chatId);
        }
    }
}
