using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Extensions.Logging;
using WinSpark.Domain.Models.Connectors;

namespace WinSpark.App.ViewModels;

public partial class MainViewModel
{
    private static readonly TimeSpan AutoLoopTriggerDebounce = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan AutoLoopForegroundRefreshCooldown = TimeSpan.FromSeconds(45);

    private readonly SemaphoreSlim _whatsAppAutoLoopLock = new(1, 1);
    private DispatcherTimer? _whatsAppAutoLoopTimer;
    private DateTime _lastAutoLoopTriggerUtc = DateTime.MinValue;
    private DateTime _lastAutoLoopForegroundRefreshUtc = DateTime.MinValue;
    private string? _autoLoopAwaitingApprovalFor;
    private string? _autoLoopLastCompletedChat;

    [ObservableProperty] private bool _isWhatsAppAutoLoopEnabled;
    [ObservableProperty] private string _whatsAppAutoLoopStatus =
        "Auto queue off — stays on your open chat; click Open on an unread chat to switch (you approve every send).";

    partial void OnIsWhatsAppAutoLoopEnabledChanged(bool value)
    {
        if (value)
        {
            WhatsAppAutoLoopStatus = "Auto queue on — open a chat in WhatsApp or click Open on an unread chat. winSpark will not switch chats automatically.";
            ClearStaleWhatsAppUnreadCache();
            StartWhatsAppAutoLoopTimer();
            _ = StartWhatsAppAutoLoopAsync();
        }
        else
        {
            StopWhatsAppAutoLoopTimer();
            _autoLoopAwaitingApprovalFor = null;
            WhatsAppAutoLoopStatus =
                "Auto queue off — stays on your open chat; click Open on an unread chat to switch (you approve every send).";
        }
    }

    private void StartWhatsAppAutoLoopTimer()
    {
        _whatsAppAutoLoopTimer ??= new DispatcherTimer { Interval = TimeSpan.FromSeconds(45) };
        _whatsAppAutoLoopTimer.Tick -= OnWhatsAppAutoLoopTimerTick;
        _whatsAppAutoLoopTimer.Tick += OnWhatsAppAutoLoopTimerTick;
        if (!_whatsAppAutoLoopTimer.IsEnabled)
            _whatsAppAutoLoopTimer.Start();
    }

    private void StopWhatsAppAutoLoopTimer()
    {
        if (_whatsAppAutoLoopTimer is null)
            return;

        _whatsAppAutoLoopTimer.Stop();
        _whatsAppAutoLoopTimer.Tick -= OnWhatsAppAutoLoopTimerTick;
    }

    private void OnWhatsAppAutoLoopTimerTick(object? sender, EventArgs e) =>
        _ = TriggerWhatsAppAutoLoopAsync();

    internal void NotifyWhatsAppAutoLoopActivity() =>
        _ = TriggerWhatsAppAutoLoopAsync();

    internal async Task ContinueWhatsAppAutoLoopAfterSendAsync()
    {
        if (!IsWhatsAppAutoLoopEnabled)
            return;

        _autoLoopAwaitingApprovalFor = null;
        _autoLoopLastCompletedChat = WhatsAppChatName;

        await RefreshWhatsAppUnreadUiAsync(requireForegroundCapture: false).ConfigureAwait(false);
        await SetAutoLoopStatusAsync(
            $"Auto queue — sent for {_autoLoopLastCompletedChat}. Open the next unread chat in WhatsApp or click Open on the list.");
    }

    private async Task StartWhatsAppAutoLoopAsync()
    {
        if (!IsWhatsAppAutoLoopEnabled)
            return;

        if (!IsWhatsAppProcessRunning())
        {
            await SetAutoLoopStatusAsync("Auto queue paused — open WhatsApp Desktop first.");
            return;
        }

        var unread = await GetUnreadChatsSnapshotAsync().ConfigureAwait(false);
        if (unread.Count == 0)
        {
            ClearStaleWhatsAppUnreadCache();
            await RefreshWhatsAppUnreadUiAsync(requireForegroundCapture: true).ConfigureAwait(false);
        }

        await TriggerWhatsAppAutoLoopAsync(force: true).ConfigureAwait(false);
    }

    private async Task TriggerWhatsAppAutoLoopAsync(bool force = false)
    {
        if (!IsWhatsAppAutoLoopEnabled)
            return;

        if (!force && DateTime.UtcNow - _lastAutoLoopTriggerUtc < AutoLoopTriggerDebounce)
            return;

        _lastAutoLoopTriggerUtc = DateTime.UtcNow;
        await ProcessWhatsAppAutoLoopAsync().ConfigureAwait(false);
    }

    private async Task ProcessWhatsAppAutoLoopAsync()
    {
        if (!IsWhatsAppAutoLoopEnabled)
            return;

        if (!await _whatsAppAutoLoopLock.WaitAsync(0).ConfigureAwait(false))
            return;

        try
        {
            if (IsAnalyzingWhatsAppConversation || IsSwitchingWhatsAppChat)
            {
                await SetAutoLoopStatusAsync("Auto queue waiting — analysis or chat switch in progress…");
                return;
            }

            await EnsureWhatsAppDiscoveryAsync().ConfigureAwait(false);

            var boundHandle = ResolveWhatsAppHandleForOperations();
            if (boundHandle <= 0)
            {
                await SetAutoLoopStatusAsync(
                    "Auto queue paused — could not bind WhatsApp window. Restore WhatsApp from the taskbar and click Refresh now.");
                return;
            }

            if (!IsWhatsAppProcessRunning())
            {
                await SetAutoLoopStatusAsync("Auto queue paused — WhatsApp is not running.");
                return;
            }

            if (await TryAdoptExistingDraftAsync().ConfigureAwait(false))
                return;

            if (IsAwaitingAutoLoopApproval())
            {
                await SetAutoLoopStatusAsync(
                    $"Waiting for you — draft ready for {_autoLoopAwaitingApprovalFor}. Click Approve & Send.");
                return;
            }

            await EnsureUnreadListForAutoLoopAsync().ConfigureAwait(false);

            var target = await PickActiveChatForAutoLoopAsync().ConfigureAwait(false);
            if (target is null)
            {
                await SetAutoLoopStatusAsync(
                    "Auto queue on — open a chat in WhatsApp or click Open on an unread chat (winSpark won't switch automatically).");
                return;
            }

            if (!await IsWhatsAppChatActiveAsync(target.ChatName).ConfigureAwait(false))
            {
                await SetAutoLoopStatusAsync(
                    $"Auto queue — open {target.ChatName} in WhatsApp or click Open on the unread list.");
                return;
            }

            await _dispatcher.InvokeAsync(() => WhatsAppChatName = target.ChatName);

            await SetAutoLoopStatusAsync($"Auto queue — analyzing {target.ChatName}…");
            await Task.Delay(900).ConfigureAwait(false);
            await AnalyzeWhatsAppConversationCoreAsync(target.ChatName).ConfigureAwait(false);

            var draftReady = await _dispatcher.InvokeAsync(() =>
                !string.IsNullOrWhiteSpace(WhatsAppDraftReplyText));

            if (!draftReady)
            {
                await SetAutoLoopStatusAsync(
                    $"Auto queue — analyze finished for {target.ChatName} but no draft was produced.");
                return;
            }

            _autoLoopAwaitingApprovalFor = target.ChatName;
            await _dispatcher.InvokeAsync(() =>
            {
                WhatsAppAutoLoopStatus =
                    $"Draft ready for {target.ChatName} — review and click Approve & Send.";
                WhatsAppPassiveMonitorStatus =
                    $"Auto queue draft at {DateTime.Now:HH:mm:ss} — awaiting your approval for {target.ChatName}.";
            });
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "WhatsApp auto queue iteration failed");
            await SetAutoLoopStatusAsync($"Auto queue error: {ex.Message}");
        }
        finally
        {
            _whatsAppAutoLoopLock.Release();
        }
    }

    private async Task<bool> TryAdoptExistingDraftAsync()
    {
        var unread = await GetUnreadChatsSnapshotAsync().ConfigureAwait(false);
        if (unread.Count == 0)
            return false;

        var draftReady = await _dispatcher.InvokeAsync(() =>
            !string.IsNullOrWhiteSpace(WhatsAppDraftReplyText));

        if (!draftReady)
            return false;

        var chatName = await _dispatcher.InvokeAsync(() => WhatsAppChatName);
        var match = unread.FirstOrDefault(c => ChatNamesMatch(c.ChatName, chatName))
                      ?? unread.FirstOrDefault(c => IsWhatsAppChatActiveSync(c.ChatName));

        if (match is null)
            return false;

        _autoLoopAwaitingApprovalFor = match.ChatName;
        await _dispatcher.InvokeAsync(() =>
        {
            WhatsAppAutoLoopStatus =
                $"Draft ready for {match.ChatName} — review and click Approve & Send (auto queue continues after send).";
        });
        return true;
    }

    private async Task EnsureUnreadListForAutoLoopAsync()
    {
        var unread = await GetUnreadChatsSnapshotAsync().ConfigureAwait(false);
        if (unread.Count > 0)
            return;

        var cachedCount = _cachedWhatsAppUnread?.UnreadChatCount ?? 0;
        var titleUnread = GetWhatsAppTitleUnreadCount(ResolveWhatsAppHandleForOperations());
        var effectiveCount = Math.Max(cachedCount, titleUnread);
        var uiCount = await _dispatcher.InvokeAsync(() => WhatsAppIncomingChats.Count);
        if (effectiveCount <= 0 && uiCount == 0)
            return;

        if (DateTime.UtcNow - _lastAutoLoopForegroundRefreshUtc < AutoLoopForegroundRefreshCooldown)
            return;

        _lastAutoLoopForegroundRefreshUtc = DateTime.UtcNow;
        await RefreshWhatsAppUnreadUiAsync(requireForegroundCapture: true).ConfigureAwait(false);
    }

    private async Task<List<UnreadChatItemViewModel>> GetUnreadChatsSnapshotAsync()
    {
        var fromUi = await _dispatcher.InvokeAsync(() =>
            WhatsAppIncomingChats
                .Where(c => c.UnreadCount > 0 && IsDisplayableUnreadChatName(c.ChatName))
                .ToList());

        if (fromUi.Count > 0)
            return fromUi;

        if (_cachedWhatsAppUnread is { Chats.Count: > 0 })
        {
            return _cachedWhatsAppUnread.Chats
                .Where(c => c.UnreadCount > 0 && IsDisplayableUnreadChatName(c.ChatName))
                .ToList();
        }

        return [];
    }

    private async Task<UnreadChatItemViewModel?> PickActiveChatForAutoLoopAsync()
    {
        var activeName = await _dispatcher.InvokeAsync(() =>
        {
            var titleChat = GetCurrentWhatsAppChatId();
            if (!string.IsNullOrWhiteSpace(titleChat) &&
                !titleChat.Equals("WhatsApp", StringComparison.OrdinalIgnoreCase))
            {
                return titleChat;
            }

            if (!string.IsNullOrWhiteSpace(WhatsAppChatName) &&
                !WhatsAppChatName.Equals("WhatsApp", StringComparison.OrdinalIgnoreCase))
            {
                return WhatsAppChatName;
            }

            return string.Empty;
        });

        if (string.IsNullOrWhiteSpace(activeName))
            return null;

        var unread = await GetUnreadChatsSnapshotAsync().ConfigureAwait(false);
        var match = unread.FirstOrDefault(c => ChatNamesMatch(c.ChatName, activeName));
        if (match is not null)
            return match;

        return new UnreadChatItemViewModel
        {
            ChatName = activeName,
            UnreadCount = 1,
            TimeDisplay = DateTime.Now.ToString("HH:mm")
        };
    }

    private bool IsAwaitingAutoLoopApproval()
    {
        if (string.IsNullOrWhiteSpace(_autoLoopAwaitingApprovalFor))
            return false;

        if (string.IsNullOrWhiteSpace(WhatsAppDraftReplyText))
            return false;

        return ChatNamesMatch(_autoLoopAwaitingApprovalFor, WhatsAppChatName) ||
               IsWhatsAppChatActiveSync(_autoLoopAwaitingApprovalFor);
    }

    private static bool IsDisplayableUnreadChatName(string chatName) =>
        !string.IsNullOrWhiteSpace(chatName) &&
        !chatName.Contains("more not visible", StringComparison.OrdinalIgnoreCase);

    private async Task<bool> IsWhatsAppChatActiveAsync(string chatName)
    {
        return await _dispatcher.InvokeAsync(() => IsWhatsAppChatActiveSync(chatName));
    }

    private bool IsWhatsAppChatActiveSync(string chatName)
    {
        var titleChat = GetCurrentWhatsAppChatId();
        if (!string.IsNullOrWhiteSpace(titleChat) &&
            !titleChat.Equals("WhatsApp", StringComparison.OrdinalIgnoreCase) &&
            ChatNamesMatch(titleChat, chatName))
        {
            return true;
        }

        if (ChatNamesMatch(WhatsAppChatName, chatName) &&
            !string.IsNullOrWhiteSpace(WhatsAppLatestMessage) &&
            !WhatsAppChatName.Equals("WhatsApp", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return false;
    }

    private static bool ChatNamesMatch(string? left, string? right)
    {
        if (string.IsNullOrWhiteSpace(left) || string.IsNullOrWhiteSpace(right))
            return false;

        left = left.Trim().TrimEnd('.', '…', ' ');
        right = right.Trim().TrimEnd('.', '…', ' ');

        if (string.Equals(left, right, StringComparison.OrdinalIgnoreCase))
            return true;

        if (left.Length >= 4 && right.StartsWith(left, StringComparison.OrdinalIgnoreCase))
            return true;

        return right.Length >= 4 && left.StartsWith(right, StringComparison.OrdinalIgnoreCase);
    }

    private async Task SetAutoLoopStatusAsync(string status)
    {
        await _dispatcher.InvokeAsync(() => WhatsAppAutoLoopStatus = status);
    }

    internal async Task<bool> SwitchWhatsAppChatCoreAsync(
        UnreadChatItemViewModel item,
        bool refreshSidebarBeforeSwitch = false,
        bool strictUnreadOnly = false)
    {
        if (item is null || !IsDisplayableUnreadChatName(item.ChatName))
            return false;

        try
        {
            var handle = ResolveWhatsAppHandleForOperations();
            if (refreshSidebarBeforeSwitch && handle > 0)
            {
                await _whatsAppSidebarScanner
                    .ScanAsync(handle, requireForegroundCapture: true)
                    .ConfigureAwait(false);
            }

            WhatsAppChatSwitchOptions? options = null;
            if (strictUnreadOnly || item.HasTrustedClickCoords)
            {
                options = new WhatsAppChatSwitchOptions
                {
                    TrustedClickScreenX = item.ClickScreenX,
                    TrustedClickScreenY = item.ClickScreenY,
                    StrictUnreadOnly = strictUnreadOnly
                };
            }

            var result = await _whatsAppChatSwitcher.SwitchToChatAsync(
                item.ChatName,
                handle > 0 ? handle : null,
                options).ConfigureAwait(false);

            await _dispatcher.InvokeAsync(() =>
            {
                WhatsAppChatName = result.Success
                    ? (string.IsNullOrWhiteSpace(result.ActiveConversationTitle) ? item.ChatName : result.ActiveConversationTitle)
                    : item.ChatName;

                if (result.Success)
                {
                    var unverified = result.Strategy.Contains("Unverified", StringComparison.OrdinalIgnoreCase);
                    WhatsAppPassiveMonitorStatus = result.Strategy.Contains("AlreadyOpen", StringComparison.OrdinalIgnoreCase)
                        ? $"Already in {item.ChatName} — ready to analyze."
                        : unverified
                            ? $"Opened {item.ChatName} at {DateTime.Now:HH:mm:ss} (header OCR inconclusive — click Analyze)."
                            : result.Strategy.Contains("HeaderOcr", StringComparison.OrdinalIgnoreCase)
                                ? $"Opened {item.ChatName} at {DateTime.Now:HH:mm:ss} (verified by header OCR)."
                                : $"Switched to {item.ChatName} at {DateTime.Now:HH:mm:ss}.";
                }
                else
                {
                    WhatsAppPassiveMonitorStatus =
                        $"Switch failed for {item.ChatName}: {result.FailureReason ?? "unknown error"}";
                }
            });

            if (result.Success)
            {
                await RefreshWhatsAppUnreadUiAsync(requireForegroundCapture: false).ConfigureAwait(false);

                if (IsWhatsAppAutoLoopEnabled)
                    _ = TriggerWhatsAppAutoLoopAsync(force: true);
            }

            return result.Success;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "WhatsApp chat switch failed for {ChatName}", item.ChatName);
            await _dispatcher.InvokeAsync(() =>
                WhatsAppPassiveMonitorStatus = $"Switch error for {item.ChatName}: {ex.Message}");
            return false;
        }
    }
}
