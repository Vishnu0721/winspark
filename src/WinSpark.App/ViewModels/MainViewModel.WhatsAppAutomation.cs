using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using WinSpark.Domain.Models.Connectors;
using WinSpark.Domain.Utilities;

namespace WinSpark.App.ViewModels;

public partial class MainViewModel
{
    private readonly SemaphoreSlim _chatRefreshGate = new(1, 1);
    private CancellationTokenSource? _chatRefreshCts;

    [ObservableProperty] private UnreadChatItemViewModel? _selectedWhatsAppChat;
    [ObservableProperty] private string _whatsAppChatScanStatus = "Click Refresh chats to load WhatsApp threads.";
    [ObservableProperty] private bool _isRefreshingWhatsAppChats;

    public bool WhatsAppChatListVisible => WhatsAppChatThreads.Count > 0;

    public ObservableCollection<UnreadChatItemViewModel> WhatsAppChatThreads { get; } = [];

    [RelayCommand(CanExecute = nameof(CanRefreshWhatsAppChats))]
    private async Task RefreshWhatsAppChatsAsync()
    {
        if (!await _chatRefreshGate.WaitAsync(0).ConfigureAwait(true))
        {
            await _dispatcher.InvokeAsync(() =>
                WhatsAppChatScanStatus = "Scan already in progress…");
            return;
        }

        _chatRefreshCts?.Cancel();
        _chatRefreshCts = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        var token = _chatRefreshCts.Token;
        long winSparkHandle = 0;
        long previousForeground = 0;

        await _dispatcher.InvokeAsync(() =>
        {
            (winSparkHandle, previousForeground) = _whatsAppGroupSender.CaptureBriefCaptureForegroundState();
            IsRefreshingWhatsAppChats = true;
            WhatsAppChatScanStatus = "Scanning WhatsApp sidebar…";
        });

        _whatsAppFetchRelayService.SuspendPolling();
        try
        {
            using var scanGuard = BeginWhatsAppForegroundScanSuppression();
            ClearStaleWhatsAppUnreadCache();
            _whatsAppSidebarScanner.InvalidateCache();
            await EnsureWhatsAppDiscoveryAsync().ConfigureAwait(true);

            var handle = ResolveWhatsAppHandleForOperations();
            if (handle <= 0)
            {
                await _dispatcher.InvokeAsync(() =>
                    WhatsAppChatScanStatus = "WhatsApp not found — open WhatsApp Desktop and try again.");
                return;
            }

            _pinnedWhatsAppOperationsHandle = handle;
            var pickable = await _whatsAppGroupSender
                .ListPickableChatsAsync(token)
                .ConfigureAwait(true);

            var scan = await _whatsAppSidebarScanner
                .ScanAsync(handle, requireForegroundCapture: true, token)
                .ConfigureAwait(true);

            var threads = MergeRefreshChatThreads(pickable, scan);

            await _dispatcher.InvokeAsync(() =>
            {
                WhatsAppChatThreads.Clear();
                foreach (var thread in threads)
                    WhatsAppChatThreads.Add(thread);

                OnPropertyChanged(nameof(WhatsAppChatListVisible));

            WhatsAppChatScanStatus = threads.Count > 0
                    ? $"Found {threads.Count} visible chat(s) — select one or type a name, then Verify binding."
                    : "No chats found — open WhatsApp on the Chats tab (full list visible) and Refresh again.";
            });
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            await _dispatcher.InvokeAsync(() =>
                WhatsAppChatScanStatus = "Scan timed out — keep chat list visible and try again.");
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "WhatsApp chat scan failed");
            await _dispatcher.InvokeAsync(() =>
                WhatsAppChatScanStatus = $"Scan failed: {ex.Message}");
        }
        finally
        {
            _whatsAppGroupSender.RestoreWinSparkAfterBriefCapture(winSparkHandle, previousForeground);
            _whatsAppFetchRelayService.ResumePolling();
            _chatRefreshGate.Release();
            await _dispatcher.InvokeAsync(() => IsRefreshingWhatsAppChats = false);
            RefreshWhatsAppChatsCommand.NotifyCanExecuteChanged();
        }
    }

    private bool CanRefreshWhatsAppChats() => !IsRefreshingWhatsAppChats;

    partial void OnIsRefreshingWhatsAppChatsChanged(bool value) =>
        RefreshWhatsAppChatsCommand.NotifyCanExecuteChanged();

    [RelayCommand]
    private async Task SaveAndStartWebhookAutomationAsync()
    {
        if (string.IsNullOrWhiteSpace(NewFetchGroupName) || string.IsNullOrWhiteSpace(NewFetchUrl))
        {
            await _dispatcher.InvokeAsync(() =>
                WhatsAppFetchRelayStatus = "Enter chat name and webhook URL before saving.");
            return;
        }

        if (IsChatBindingVerified != true || IsWebhookVerified != true)
        {
            await _dispatcher.InvokeAsync(() =>
                WhatsAppFetchRelayStatus = "Verify chat binding ✓ and webhook URL ✓ before starting.");
            return;
        }

        await SaveWebhookBindingCoreAsync().ConfigureAwait(true);
        RecordMonitorActivity(NewFetchGroupName.Trim(), "Config", "Monitoring configuration saved");

        if (!IsWhatsAppFetchRelayEnabled)
        {
            _suppressRelayToggle = true;
            await _dispatcher.InvokeAsync(() => IsWhatsAppFetchRelayEnabled = true);
            _suppressRelayToggle = false;
        }
        else
        {
            await _whatsAppFetchRelayService.TriggerPollNowAsync().ConfigureAwait(true);
            await _dispatcher.InvokeAsync(RefreshFetchRelayStatusAsync);
        }

        await _dispatcher.InvokeAsync(() =>
            WhatsAppFetchRelayStatus =
                $"Monitoring active — polling every {NewFetchPollIntervalSeconds}s for {NewFetchGroupName.Trim()}.");
    }

    private static List<UnreadChatItemViewModel> MergeRefreshChatThreads(
        IReadOnlyList<WhatsAppSidebarChatInfo> pickable,
        WhatsAppSidebarScanResult scan)
    {
        var merged = new Dictionary<string, UnreadChatItemViewModel>(StringComparer.OrdinalIgnoreCase);

        void AddOrMerge(WhatsAppSidebarChatInfo chat)
        {
            var name = WhatsAppChatNameRules.SanitizePickableChatName(chat.ChatName);
            if (!WhatsAppChatNameRules.IsPickableChatName(name))
                return;

            chat = new WhatsAppSidebarChatInfo
            {
                ChatName = name,
                UnreadCount = chat.UnreadCount,
                ClickScreenX = chat.ClickScreenX,
                ClickScreenY = chat.ClickScreenY
            };
            var existingKey = WhatsAppChatNameRules.FindPickableMergeKey(merged.Keys, name);
            if (existingKey is null)
            {
                merged[name] = ToRefreshThread(chat);
                return;
            }

            var existing = merged[existingKey];
            var mergedInfo = WhatsAppChatNameRules.MergePickableChatInfo(
                new WhatsAppSidebarChatInfo
                {
                    ChatName = existing.ChatName,
                    UnreadCount = existing.UnreadCount,
                    ClickScreenX = existing.ClickScreenX,
                    ClickScreenY = existing.ClickScreenY
                },
                chat);

            if (!string.Equals(existingKey, mergedInfo.ChatName, StringComparison.OrdinalIgnoreCase))
                merged.Remove(existingKey);

            merged[mergedInfo.ChatName.Trim()] = ToRefreshThread(
                mergedInfo,
                unreadCount: mergedInfo.UnreadCount,
                clickX: mergedInfo.ClickScreenX,
                clickY: mergedInfo.ClickScreenY);
        }

        foreach (var chat in pickable)
            AddOrMerge(chat);

        foreach (var chat in scan.Chats)
            AddOrMerge(chat);

        return CollapseRefreshPickerDuplicates(merged.Values);
    }

    private static List<UnreadChatItemViewModel> CollapseRefreshPickerDuplicates(
        IEnumerable<UnreadChatItemViewModel> items)
    {
        var ordered = items
            .OrderByDescending(c => c.HasTrustedClickCoords)
            .ThenByDescending(c => c.ChatName.Length)
            .ThenByDescending(c => c.UnreadCount)
            .ToList();

        var kept = new List<UnreadChatItemViewModel>(ordered.Count);
        foreach (var item in ordered)
        {
            if (kept.Any(k => WhatsAppChatNameRules.PickerLabelsReferToSameChat(item.ChatName, k.ChatName)))
                continue;

            kept.Add(item);
        }

        return kept.OrderBy(c => c.ChatName, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static UnreadChatItemViewModel ToRefreshThread(
        WhatsAppSidebarChatInfo chat,
        int? unreadCount = null,
        int clickX = 0,
        int clickY = 0) =>
        new()
        {
            ChatName = WhatsAppChatNameRules.NormalizePickableChatName(chat.ChatName.Trim()),
            UnreadCount = unreadCount ?? chat.UnreadCount,
            TimeDisplay = DateTime.Now.ToString("HH:mm"),
            ClickScreenX = clickX > 0 ? clickX : chat.ClickScreenX,
            ClickScreenY = clickY > 0 ? clickY : chat.ClickScreenY
        };

    private static List<UnreadChatItemViewModel> BuildAllChatThreadsFromScan(WhatsAppSidebarScanResult scan) =>
        scan.Chats
            .Where(c => WhatsAppChatNameRules.IsPickableChatName(c.ChatName))
            .GroupBy(c => c.ChatName.Trim(), StringComparer.OrdinalIgnoreCase)
            .Select(g =>
            {
                var c = g.First();
                return new UnreadChatItemViewModel
                {
                    ChatName = c.ChatName.Trim(),
                    UnreadCount = c.UnreadCount,
                    TimeDisplay = DateTime.Now.ToString("HH:mm"),
                    ClickScreenX = c.ClickScreenX,
                    ClickScreenY = c.ClickScreenY
                };
            })
            .OrderBy(c => c.ChatName, StringComparer.OrdinalIgnoreCase)
            .ToList();
}
