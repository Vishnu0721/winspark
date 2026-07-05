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

        await _dispatcher.InvokeAsync(() =>
        {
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

            var threads = pickable
                .Select(c => new UnreadChatItemViewModel
                {
                    ChatName = c.ChatName.Trim(),
                    UnreadCount = c.UnreadCount,
                    TimeDisplay = DateTime.Now.ToString("HH:mm"),
                    ClickScreenX = c.ClickScreenX,
                    ClickScreenY = c.ClickScreenY
                })
                .ToList();

            if (threads.Count == 0)
            {
                var scan = await _whatsAppSidebarScanner
                    .ScanAsync(handle, requireForegroundCapture: true, token)
                    .ConfigureAwait(true);
                threads = BuildAllChatThreadsFromScan(scan);
            }

            await _dispatcher.InvokeAsync(() =>
            {
                WhatsAppChatThreads.Clear();
                foreach (var thread in threads)
                    WhatsAppChatThreads.Add(thread);

                OnPropertyChanged(nameof(WhatsAppChatListVisible));

            WhatsAppChatScanStatus = threads.Count > 0
                    ? $"Found {threads.Count} visible chat(s) — select one or type a name, then Verify binding."
                    : "No chats found — open WhatsApp on the Chats tab (full list visible) and Refresh again.";

                if (SelectedWhatsAppChat is null && threads.Count > 0)
                    SelectedWhatsAppChat = threads[0];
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
