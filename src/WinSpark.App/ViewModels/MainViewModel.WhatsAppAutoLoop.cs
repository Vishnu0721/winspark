using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Extensions.Logging;
using WinSpark.Domain.Models.Connectors;
using WinSpark.Domain.Utilities;
using WinSpark.Infrastructure.Connectors.WhatsApp;

namespace WinSpark.App.ViewModels;

public partial class MainViewModel
{
    private static readonly TimeSpan AutoLoopTriggerDebounce = TimeSpan.FromSeconds(8);
    private static readonly TimeSpan AutoLoopForegroundRefreshCooldown = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan AutoLoopPollInterval = TimeSpan.FromSeconds(20);

    private readonly SemaphoreSlim _whatsAppAutoLoopLock = new(1, 1);
    private DispatcherTimer? _whatsAppAutoLoopTimer;
    private DateTime _lastAutoLoopTriggerUtc = DateTime.MinValue;
    private DateTime _lastAutoLoopForegroundRefreshUtc = DateTime.MinValue;
    private string? _autoLoopAwaitingApprovalFor;
    private string? _autoLoopLastCompletedChat;
    private string? _autoLoopLastFailedChat;
    private DateTime _autoLoopLastFailedUtc = DateTime.MinValue;
    private static readonly TimeSpan AutoLoopFailureCooldown = TimeSpan.FromSeconds(60);
    private DateTime _lastWhatsAppSendCompletedUtc = DateTime.MinValue;
    private int _autoLoopRetryScheduled;
    private int _autoLoopProcessingDepth;
    private readonly Dictionary<string, string> _awaitingSenderReplyByChat = new(StringComparer.OrdinalIgnoreCase);

    [ObservableProperty] private bool _isWhatsAppAutoLoopEnabled;
    [ObservableProperty] private string _whatsAppAutoLoopStatus =
        "Auto queue off — stays on your open chat; click Open on an unread chat to switch (you approve every send).";

    partial void OnIsWhatsAppAutoLoopEnabledChanged(bool value)
    {
        if (value && IsWhatsAppFetchRelayEnabled)
        {
            IsWhatsAppFetchRelayEnabled = false;
            WhatsAppFetchRelayStatus = "Fetch-Webhook paused — auto queue is active.";
        }

        if (value)
        {
            _logger.LogInformation("WhatsApp auto queue enabled");
            WhatsAppAutoLoopStatus = "Auto queue on — winSpark will scan unread chats, open each one, and draft replies for your approval.";
            ClearStaleWhatsAppUnreadCache();
            var handle = ResolveWhatsAppHandleForOperations();
            if (handle > 0)
                _pinnedWhatsAppOperationsHandle = handle;
            StartWhatsAppAutoLoopTimer();
            _ = StartWhatsAppAutoLoopAsync();
        }
        else
        {
            _logger.LogInformation("WhatsApp auto queue disabled");
            StopWhatsAppAutoLoopTimer();
            _autoLoopAwaitingApprovalFor = null;
            WhatsAppAutoLoopStatus =
                "Auto queue off — stays on your open chat; click Open on an unread chat to switch (you approve every send).";
        }
    }

    private void StartWhatsAppAutoLoopTimer()
    {
        _whatsAppAutoLoopTimer ??= new DispatcherTimer { Interval = AutoLoopPollInterval };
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

    internal async Task NotifyWhatsAppAutoLoopSendFailedAsync()
    {
        if (!IsWhatsAppAutoLoopEnabled)
            return;

        _autoLoopAwaitingApprovalFor = null;
        if (!string.IsNullOrWhiteSpace(WhatsAppChatName))
        {
            _autoLoopLastFailedChat = WhatsAppChatName;
            _autoLoopLastFailedUtc = DateTime.UtcNow;
        }

        await SetAutoLoopStatusAsync(
            $"Send failed for {WhatsAppChatName} — keep the chat open in WhatsApp and click Send reply again.");
    }

    internal async Task ContinueWhatsAppAutoLoopAfterSendAsync()
    {
        if (!IsWhatsAppAutoLoopEnabled)
            return;

        _autoLoopAwaitingApprovalFor = null;
        _autoLoopLastCompletedChat = WhatsAppChatName;
        _autoLoopLastFailedChat = null;
        _lastWhatsAppSendCompletedUtc = DateTime.UtcNow;

        await _dispatcher.InvokeAsync(ActivateWinSparkMainWindow);
        await RefreshWhatsAppUnreadUiAsync(requireForegroundCapture: false).ConfigureAwait(false);
        await SetAutoLoopStatusAsync(
            $"Auto queue — sent for {_autoLoopLastCompletedChat}. Opening next unread chat…");

        _ = AdvanceAutoQueueToNextUnreadAsync();
    }

    private async Task AdvanceAutoQueueToNextUnreadAsync()
    {
        try
        {
            await Task.Delay(3500).ConfigureAwait(false);
            if (!IsWhatsAppAutoLoopEnabled)
                return;

            await RefreshWhatsAppUnreadUiAsync(requireForegroundCapture: true).ConfigureAwait(false);
            await TriggerWhatsAppAutoLoopAsync(force: true).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Auto queue advance to next unread failed");
        }
    }

    internal void ScheduleAutoLoopRetryIfBusy()
    {
        if (Interlocked.CompareExchange(ref _autoLoopRetryScheduled, 1, 0) != 0)
            return;

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(5000).ConfigureAwait(false);
                if (IsWhatsAppAutoLoopEnabled)
                {
                    _logger.LogDebug("Auto queue retrying after busy lock");
                    await TriggerWhatsAppAutoLoopAsync(force: true).ConfigureAwait(false);
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Auto queue retry after busy lock failed");
            }
            finally
            {
                Interlocked.Exchange(ref _autoLoopRetryScheduled, 0);
            }
        });
    }

    internal void MarkWhatsAppSendCompleted() =>
        _lastWhatsAppSendCompletedUtc = DateTime.UtcNow;

    internal void MarkChatAwaitingSenderReply(string chatName, string incomingMessage)
    {
        if (string.IsNullOrWhiteSpace(chatName))
            return;

        var trimmed = chatName.Trim();
        var existingKey = FindAwaitingSenderReplyKey(trimmed);
        if (existingKey is not null && !string.Equals(existingKey, trimmed, StringComparison.OrdinalIgnoreCase))
            _awaitingSenderReplyByChat.Remove(existingKey);

        _awaitingSenderReplyByChat[trimmed] = NormalizeIncomingMessageKey(incomingMessage);
        _autoLoopLastCompletedChat = trimmed;
        SuppressWhatsAppActivityHandling(TimeSpan.FromSeconds(20));
        _logger.LogInformation("Auto queue awaiting sender reply for {ChatName}", trimmed);
    }

    internal bool IsChatAwaitingSenderReply(string? chatName)
    {
        if (string.IsNullOrWhiteSpace(chatName))
            return false;

        return FindAwaitingSenderReplyKey(chatName) is not null;
    }

    internal bool ShouldSkipAutoAnalyzeForAwaitingSender(string? chatName)
    {
        if (!IsChatAwaitingSenderReply(chatName))
            return false;

        return !ChatHasUnreadBadgeSync(chatName);
    }

    internal bool ChatHasUnreadBadgeSync(string? chatName)
    {
        if (string.IsNullOrWhiteSpace(chatName))
            return false;

        return WhatsAppIncomingChats.Any(c => ChatNamesMatch(c.ChatName, chatName) && c.UnreadCount > 0) ||
               (_cachedWhatsAppUnread?.Chats.Any(c => ChatNamesMatch(c.ChatName, chatName) && c.UnreadCount > 0) == true);
    }

    internal void ClearChatAwaitingSenderReply(string? chatName) =>
        TryClearAwaitingSenderReply(chatName);

    internal bool TryClearAwaitingSenderReply(string? chatName, string? reason = null)
    {
        var key = FindAwaitingSenderReplyKey(chatName);
        if (key is null)
            return false;

        if (!_awaitingSenderReplyByChat.Remove(key))
            return false;

        _logger.LogInformation(
            "Auto queue cleared awaiting-sender for {ChatName}{Detail}",
            key,
            string.IsNullOrWhiteSpace(reason) ? string.Empty : $" ({reason})");
        return true;
    }

    internal bool ReconcileAwaitingSenderRepliesFromChats(IEnumerable<UnreadChatItemViewModel> chats)
    {
        if (_awaitingSenderReplyByChat.Count == 0)
            return false;

        var cleared = false;
        foreach (var chat in chats.Where(c => c.UnreadCount > 0))
        {
            if (TryClearAwaitingSenderReply(chat.ChatName, "unread badge"))
                cleared = true;
        }

        return cleared;
    }

    internal async Task<bool> ReconcileAwaitingSenderRepliesAsync()
    {
        var unread = await GetUnreadChatsSnapshotAsync().ConfigureAwait(false);
        return ReconcileAwaitingSenderRepliesFromChats(unread);
    }

    internal bool TryClearAwaitingFromNotification(Domain.Entities.NotificationEntity notification)
    {
        var chatName = ExtractChatNameFromNotification(notification);
        return TryClearAwaitingSenderReply(chatName, "notification");
    }

    private static string ExtractChatNameFromNotification(Domain.Entities.NotificationEntity notification)
    {
        var title = notification.Title.Trim();
        var colon = title.IndexOf(':');
        return colon > 0 ? title[..colon].Trim() : title;
    }

    private string? FindAwaitingSenderReplyKey(string? chatName)
    {
        if (string.IsNullOrWhiteSpace(chatName))
            return null;

        var trimmed = chatName.Trim();
        if (_awaitingSenderReplyByChat.ContainsKey(trimmed))
            return trimmed;

        return _awaitingSenderReplyByChat.Keys.FirstOrDefault(k => ChatNamesMatch(k, trimmed));
    }

    internal void TryClearAwaitingSenderReplyOnNewActivity(string? chatName, string? messagePreview, int unreadCount)
    {
        var key = FindAwaitingSenderReplyKey(chatName);
        if (key is null)
            return;

        if (unreadCount > 0 || ChatHasUnreadBadgeSync(chatName))
        {
            _awaitingSenderReplyByChat.Remove(key);
            _logger.LogInformation("Auto queue cleared awaiting-sender for {ChatName} (activity/unread)", key);
            return;
        }

        if (!string.IsNullOrWhiteSpace(messagePreview) &&
            _awaitingSenderReplyByChat.TryGetValue(key, out var prior) &&
            !IncomingMessagesMatch(prior, messagePreview))
        {
            _awaitingSenderReplyByChat.Remove(key);
            _logger.LogInformation("Auto queue cleared awaiting-sender for {ChatName} (new preview)", key);
        }
    }

    internal bool HasNewIncomingSinceReply(string chatName, string latestIncoming)
    {
        var key = FindAwaitingSenderReplyKey(chatName);
        if (key is null)
            return true;

        if (ChatHasUnreadBadgeSync(chatName))
            return true;

        if (!_awaitingSenderReplyByChat.TryGetValue(key, out var prior))
            return true;

        return !IncomingMessagesMatch(prior, latestIncoming);
    }

    /// <summary>OCR/text only — ignores sidebar unread badges (used by AI reply monitor).</summary>
    internal bool HasNewIncomingSinceReplyOcrOnly(string chatName, string latestIncoming)
    {
        var key = FindAwaitingSenderReplyKey(chatName);
        if (key is null)
            return true;

        if (!_awaitingSenderReplyByChat.TryGetValue(key, out var prior))
            return true;

        return !IncomingMessagesMatch(prior, latestIncoming);
    }

    private async Task SyncWhatsAppActiveChatNameAsync()
    {
        var handle = ResolveWhatsAppHandleForOperations();
        if (handle <= 0)
            return;

        var openChat = ResolveOpenChatName(handle);
        if (string.IsNullOrWhiteSpace(openChat) ||
            openChat.Equals("WhatsApp", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        await _dispatcher.InvokeAsync(() =>
        {
            if (!ChatNamesMatch(WhatsAppChatName, openChat))
                WhatsAppChatName = openChat;
        });
    }

    private static string NormalizeIncomingMessageKey(string message) =>
        string.Join(' ', message.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).Trim();

    private static bool IncomingMessagesMatch(string? left, string? right)
    {
        left = NormalizeIncomingMessageKey(left ?? string.Empty);
        right = NormalizeIncomingMessageKey(right ?? string.Empty);
        if (string.IsNullOrWhiteSpace(left) || string.IsNullOrWhiteSpace(right))
            return false;

        if (string.Equals(left, right, StringComparison.OrdinalIgnoreCase))
            return true;

        const int minPrefix = 24;
        return left.Length >= minPrefix && right.StartsWith(left, StringComparison.OrdinalIgnoreCase) ||
               right.Length >= minPrefix && left.StartsWith(right, StringComparison.OrdinalIgnoreCase);
    }

    private static void ActivateWinSparkMainWindow()
    {
        if (System.Windows.Application.Current?.MainWindow is not System.Windows.Window window)
            return;

        if (window.WindowState == System.Windows.WindowState.Minimized)
            window.WindowState = System.Windows.WindowState.Normal;

        window.Activate();
        window.Focus();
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

        await SyncWhatsAppActiveChatNameAsync().ConfigureAwait(false);
        ClearStaleWhatsAppUnreadCache();
        await RefreshWhatsAppUnreadUiAsync(requireForegroundCapture: true).ConfigureAwait(false);

        await TriggerWhatsAppAutoLoopAsync(force: true).ConfigureAwait(false);
    }

    private async Task TriggerWhatsAppAutoLoopAsync(bool force = false)
    {
        if (!IsWhatsAppAutoLoopEnabled)
            return;

        if (!force && DateTime.UtcNow - _lastAutoLoopTriggerUtc < AutoLoopTriggerDebounce)
        {
            _logger.LogDebug("Auto queue trigger debounced");
            return;
        }

        _lastAutoLoopTriggerUtc = DateTime.UtcNow;
        _logger.LogDebug("Auto queue processing started (force={Force})", force);
        await ProcessWhatsAppAutoLoopAsync().ConfigureAwait(false);
    }

    private async Task ProcessWhatsAppAutoLoopAsync()
    {
        if (!IsWhatsAppAutoLoopEnabled || IsWhatsAppFetchRelayEnabled)
            return;

        if (!await _whatsAppAutoLoopLock.WaitAsync(0).ConfigureAwait(false))
        {
            _logger.LogDebug("Auto queue busy — scheduling retry");
            ScheduleAutoLoopRetryIfBusy();
            return;
        }

        Interlocked.Increment(ref _autoLoopProcessingDepth);
        try
        {
            if (IsAnalyzingWhatsAppConversation || IsSwitchingWhatsAppChat)
            {
                await SetAutoLoopStatusAsync("Auto queue waiting — analysis or chat switch in progress…");
                return;
            }

            await EnsureWhatsAppDiscoveryAsync().ConfigureAwait(false);
            await SyncWhatsAppActiveChatNameAsync().ConfigureAwait(false);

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

            if (await IsAwaitingAutoLoopApprovalAsync().ConfigureAwait(false))
            {
                await SetAutoLoopStatusAsync(
                    $"Waiting for you — draft ready for {_autoLoopAwaitingApprovalFor}. Click Approve & Send.");
                return;
            }

            await EnsureUnreadListForAutoLoopAsync(force: true).ConfigureAwait(false);

            if (await ReconcileAwaitingSenderRepliesAsync().ConfigureAwait(false))
            {
                _logger.LogInformation("Auto queue detected sender reply — resuming capture");
                await SetAutoLoopStatusAsync("Auto queue — sender replied, capturing new message…").ConfigureAwait(false);
            }

            var target = await PickActiveChatForAutoLoopAsync().ConfigureAwait(false);
            if (target is null)
            {
                var unread = await GetUnreadChatsSnapshotAsync().ConfigureAwait(false);
                if (unread.Count == 0)
                {
                    await RefreshWhatsAppUnreadUiAsync(requireForegroundCapture: true).ConfigureAwait(false);
                    unread = await GetUnreadChatsSnapshotAsync().ConfigureAwait(false);
                }

                var nextUnread = unread.FirstOrDefault(c => !IsChatAwaitingSenderReply(c.ChatName));
                if (nextUnread is not null)
                {
                    await SetAutoLoopStatusAsync($"Auto queue — opening {nextUnread.ChatName}…");
                    var opened = await SwitchWhatsAppChatCoreAsync(
                        nextUnread,
                        refreshSidebarBeforeSwitch: true,
                        strictUnreadOnly: nextUnread.HasTrustedClickCoords).ConfigureAwait(false);
                    if (!opened)
                    {
                        await SetAutoLoopStatusAsync(
                            $"Auto queue — could not open {nextUnread.ChatName}. Click Open on the unread list or open the chat in WhatsApp.");
                        return;
                    }

                    await Task.Delay(300).ConfigureAwait(false);
                    target = nextUnread;
                }
                else if (unread.Count > 0)
                {
                    if (await ReconcileAwaitingSenderRepliesAsync().ConfigureAwait(false))
                    {
                        unread = await GetUnreadChatsSnapshotAsync().ConfigureAwait(false);
                        var replied = unread.FirstOrDefault(c => !IsChatAwaitingSenderReply(c.ChatName));
                        if (replied is not null)
                        {
                            await SetAutoLoopStatusAsync($"Auto queue — opening {replied.ChatName} (new reply)…");
                            var opened = await SwitchWhatsAppChatCoreAsync(
                                replied,
                                refreshSidebarBeforeSwitch: true,
                                strictUnreadOnly: replied.HasTrustedClickCoords).ConfigureAwait(false);
                            if (opened)
                            {
                                await Task.Delay(300).ConfigureAwait(false);
                                target = replied;
                            }
                        }
                    }

                    if (target is null)
                    {
                        await SetAutoLoopStatusAsync(
                            "Auto queue — waiting for sender replies on open chats before opening more.");
                        return;
                    }
                }
                else
                {
                    await SetAutoLoopStatusAsync(
                        "Auto queue on — open a chat in WhatsApp or click Open on an unread chat.");
                    return;
                }
            }

            if (IsChatAwaitingSenderReply(target.ChatName) && !ChatHasUnreadBadgeSync(target.ChatName))
            {
                await SetAutoLoopStatusAsync(
                    $"Auto queue — waiting for a new message from {target.ChatName} before drafting again.");
                return;
            }

            if (IsChatAwaitingSenderReply(target.ChatName))
                TryClearAwaitingSenderReply(target.ChatName, "unread badge before analyze");

            if (!WhatsAppConversationStateHelper.IsConversationOpen(boundHandle))
            {
                var unreadForOpen = await GetUnreadChatsSnapshotAsync().ConfigureAwait(false);
                var toOpen = unreadForOpen.FirstOrDefault(c => !IsChatAwaitingSenderReply(c.ChatName));
                if (toOpen is null)
                {
                    await SetAutoLoopStatusAsync(
                        "Auto queue — no chat open in WhatsApp. Click Open on an unread chat (home screen is OK for the list).");
                    return;
                }

                await SetAutoLoopStatusAsync($"Auto queue — opening {toOpen.ChatName}…");
                var opened = await SwitchWhatsAppChatCoreAsync(
                    toOpen,
                    refreshSidebarBeforeSwitch: false,
                    strictUnreadOnly: toOpen.HasTrustedClickCoords).ConfigureAwait(false);
                if (!opened)
                {
                    await SetAutoLoopStatusAsync(
                        $"Auto queue — could not open {toOpen.ChatName}. Click Open on the unread list.");
                    return;
                }

                await Task.Delay(300).ConfigureAwait(false);
                target = toOpen;
            }

            await _dispatcher.InvokeAsync(() => WhatsAppChatName = target.ChatName);

            await SetAutoLoopStatusAsync($"Auto queue — analyzing {target.ChatName}…");
            _logger.LogInformation("Auto queue analyzing {ChatName}", target.ChatName);
            await Task.Delay(300).ConfigureAwait(false);
            await AnalyzeWhatsAppConversationCoreAsync(target.ChatName, respectAwaitingSender: true).ConfigureAwait(false);

            var draftReady = await _dispatcher.InvokeAsync(() =>
                !string.IsNullOrWhiteSpace(WhatsAppDraftReplyText));

            if (!draftReady)
            {
                _autoLoopLastFailedChat = target.ChatName;
                _autoLoopLastFailedUtc = DateTime.UtcNow;
                await SetAutoLoopStatusAsync(
                    $"Auto queue — analyze finished for {target.ChatName} but no draft was produced.");
                return;
            }

            _autoLoopLastFailedChat = null;

            _autoLoopAwaitingApprovalFor = target.ChatName;
            _logger.LogInformation("Auto queue draft ready for {ChatName}", target.ChatName);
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
            Interlocked.Decrement(ref _autoLoopProcessingDepth);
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

    private async Task EnsureUnreadListForAutoLoopAsync(bool force = false)
    {
        var unread = await GetUnreadChatsSnapshotAsync().ConfigureAwait(false);
        if (unread.Count > 0)
            return;

        var cachedCount = _cachedWhatsAppUnread?.UnreadChatCount ?? 0;
        var titleUnread = GetWhatsAppTitleUnreadCount(ResolveWhatsAppHandleForOperations());
        var effectiveCount = Math.Max(cachedCount, titleUnread);
        var uiCount = await _dispatcher.InvokeAsync(() => WhatsAppIncomingChats.Count);
        if (!force && effectiveCount <= 0 && uiCount == 0)
            return;

        if (!force && DateTime.UtcNow - _lastAutoLoopForegroundRefreshUtc < AutoLoopForegroundRefreshCooldown)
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

        if (IsChatAwaitingSenderReply(activeName) && !ChatHasUnreadBadgeSync(activeName))
            return null;

        var handle = ResolveWhatsAppHandleForOperations();
        if (handle > 0 && !WhatsAppConversationStateHelper.IsConversationOpen(handle))
            return null;

        if (ChatNamesMatch(_autoLoopLastFailedChat, activeName) &&
            DateTime.UtcNow - _autoLoopLastFailedUtc < AutoLoopFailureCooldown)
        {
            return null;
        }

        var unread = await GetUnreadChatsSnapshotAsync().ConfigureAwait(false);
        var match = unread.FirstOrDefault(c => ChatNamesMatch(c.ChatName, activeName));
        if (match is not null)
        {
            if (IsChatAwaitingSenderReply(match.ChatName) && !ChatHasUnreadBadgeSync(match.ChatName))
                return null;

            return match;
        }

        // Only analyze the open chat when it still has unread messages.
        if (unread.Count > 0)
            return null;

        return new UnreadChatItemViewModel
        {
            ChatName = activeName,
            UnreadCount = 0,
            TimeDisplay = DateTime.Now.ToString("HH:mm")
        };
    }

    private bool IsAwaitingAutoLoopApprovalSync()
    {
        if (string.IsNullOrWhiteSpace(_autoLoopAwaitingApprovalFor))
            return false;

        if (string.IsNullOrWhiteSpace(WhatsAppDraftReplyText))
            return false;

        return ChatNamesMatch(_autoLoopAwaitingApprovalFor, WhatsAppChatName) ||
               IsWhatsAppChatActiveSync(_autoLoopAwaitingApprovalFor);
    }

    private async Task<bool> IsAwaitingAutoLoopApprovalAsync() =>
        await _dispatcher.InvokeAsync(IsAwaitingAutoLoopApprovalSync);

    private static bool IsDisplayableUnreadChatName(string chatName) =>
        !string.IsNullOrWhiteSpace(chatName) &&
        !chatName.Contains("more not visible", StringComparison.OrdinalIgnoreCase) &&
        WhatsAppChatNameRules.IsLikelyChatName(chatName);

    private async Task<bool> IsWhatsAppChatActiveAsync(string chatName)
    {
        return await _dispatcher.InvokeAsync(() => IsWhatsAppChatActiveSync(chatName));
    }

    private bool IsWhatsAppChatActiveSync(string chatName)
    {
        var handle = ResolveWhatsAppHandleForOperations();
        if (handle > 0)
        {
            var openChat = ResolveOpenChatName(handle);
            if (!string.IsNullOrWhiteSpace(openChat) && ChatNamesMatch(openChat, chatName))
                return true;
        }

        var titleChat = GetCurrentWhatsAppChatId();
        if (!string.IsNullOrWhiteSpace(titleChat) &&
            !titleChat.Equals("WhatsApp", StringComparison.OrdinalIgnoreCase) &&
            !titleChat.Equals("WhatsApp_Default", StringComparison.OrdinalIgnoreCase) &&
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

        const int minPrefixLength = 6;
        if (left.Length >= minPrefixLength && right.StartsWith(left, StringComparison.OrdinalIgnoreCase))
            return true;

        return right.Length >= minPrefixLength && left.StartsWith(right, StringComparison.OrdinalIgnoreCase);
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
                ClearChatAwaitingSenderReply(item.ChatName);
                _autoLoopLastCompletedChat = null;
                _autoLoopLastFailedChat = null;
                await RefreshWhatsAppUnreadUiAsync(requireForegroundCapture: false).ConfigureAwait(false);

                if (IsWhatsAppAutoLoopEnabled && Volatile.Read(ref _autoLoopProcessingDepth) == 0)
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
