using System.Collections.ObjectModel;
using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using WinSpark.AI.Agents.Communication;
using WinSpark.Domain.Interfaces.Connectors;
using WinSpark.Domain.Models.Connectors;
using WinSpark.Domain.Utilities;

namespace WinSpark.App.ViewModels;

public partial class MainViewModel
{
    private static readonly TimeSpan WhatsAppActivitySuppressDuration = TimeSpan.FromSeconds(12);
    private static readonly TimeSpan ForegroundScanSuppressDuration = TimeSpan.FromSeconds(15);

    private DateTime _suppressWhatsAppActivityUntilUtc = DateTime.MinValue;
    private int _whatsAppForegroundScanDepth;
    private DateTime _lastWhatsAppActivityHandledUtc = DateTime.MinValue;
    private DateTime _lastWhatsAppActivityForegroundRefreshUtc = DateTime.MinValue;
    private WhatsAppUnreadUiSnapshot? _cachedWhatsAppUnread;
    private long _pinnedWhatsAppOperationsHandle;
    private IWhatsAppChatSwitcher _whatsAppChatSwitcher = null!;
    private IWhatsAppSidebarScanner _whatsAppSidebarScanner = null!;

    [ObservableProperty] private string _whatsAppPassiveMonitorStatus = "Monitoring active — unread chats refresh automatically.";
    [ObservableProperty] private bool _isSwitchingWhatsAppChat;

    public ObservableCollection<UnreadChatItemViewModel> WhatsAppIncomingChats { get; } = [];

    private void InitializeWhatsAppMonitoring(
        IWhatsAppChatSwitcher whatsAppChatSwitcher,
        IWhatsAppSidebarScanner whatsAppSidebarScanner)
    {
        _whatsAppChatSwitcher = whatsAppChatSwitcher;
        _whatsAppSidebarScanner = whatsAppSidebarScanner;
    }

    internal bool ShouldSuppressWhatsAppActivityHandling() =>
        DateTime.UtcNow < _suppressWhatsAppActivityUntilUtc;

    internal void SuppressWhatsAppActivityHandling(TimeSpan? duration = null) =>
        _suppressWhatsAppActivityUntilUtc = DateTime.UtcNow.Add(duration ?? WhatsAppActivitySuppressDuration);

    internal bool IsWhatsAppForegroundScanActive => _whatsAppForegroundScanDepth > 0;

    internal IDisposable BeginWhatsAppForegroundScanSuppression()
    {
        SuppressWhatsAppActivityHandling(ForegroundScanSuppressDuration);
        Interlocked.Increment(ref _whatsAppForegroundScanDepth);
        return new WhatsAppForegroundScanScope(this);
    }

    private void EndWhatsAppForegroundScanSuppression() =>
        Interlocked.Decrement(ref _whatsAppForegroundScanDepth);

    [RelayCommand]
    private async Task RefreshWhatsAppIncomingMessagesAsync()
    {
        using var scanGuard = BeginWhatsAppForegroundScanSuppression();
        ClearStaleWhatsAppUnreadCache();
        _whatsAppSidebarScanner.InvalidateCache();
        WhatsAppPassiveMonitorStatus = "Scanning WhatsApp sidebar (one brief focus)…";
        await EnsureWhatsAppDiscoveryAsync().ConfigureAwait(false);
        var resolvedHandle = ResolveWhatsAppHandleForOperations();
        if (resolvedHandle > 0)
            _pinnedWhatsAppOperationsHandle = resolvedHandle;
        await RefreshWhatsAppUnreadUiAsync(requireForegroundCapture: true).ConfigureAwait(false);
    }

    [RelayCommand]
    private async Task SwitchWhatsAppChatAsync(UnreadChatItemViewModel? item)
    {
        if (item is null || string.IsNullOrWhiteSpace(item.ChatName) ||
            item.ChatName.Contains("more not visible", StringComparison.OrdinalIgnoreCase))
            return;

        if (IsSwitchingWhatsAppChat)
            return;

        IsSwitchingWhatsAppChat = true;
        try
        {
            StatusMessage = $"Switching WhatsApp to {item.ChatName}…";
            using var scanGuard = BeginWhatsAppForegroundScanSuppression();

            var hasNamedRow = WhatsAppIncomingChats.Any(c =>
                c.UnreadCount > 0 &&
                ChatNamesMatch(c.ChatName, item.ChatName));
            if (!hasNamedRow)
                await RefreshWhatsAppUnreadUiAsync(requireForegroundCapture: true).ConfigureAwait(false);

            var success = await SwitchWhatsAppChatCoreAsync(item, refreshSidebarBeforeSwitch: true)
                .ConfigureAwait(false);

            await _dispatcher.InvokeAsync(() =>
            {
                if (success)
                {
                    StatusMessage = $"WhatsApp chat opened: {item.ChatName}";
                    WhatsAppIntelligenceStatus =
                        "Chat opened — capturing latest message and drafting a reply…";
                }
                else
                {
                    StatusMessage = $"Could not switch to {item.ChatName} — try Refresh incoming list first.";
                }
            });

            if (success)
                await TryAutoCaptureWhatsAppAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "WhatsApp chat switch failed for {ChatName}", item.ChatName);
            await _dispatcher.InvokeAsync(() =>
            {
                WhatsAppPassiveMonitorStatus = $"Switch error for {item.ChatName}: {ex.Message}";
                StatusMessage = $"Switch failed: {ex.Message}";
            });
        }
        finally
        {
            await _dispatcher.InvokeAsync(() => IsSwitchingWhatsAppChat = false);
        }
    }

    private Task SyncWhatsAppIncomingUiFromCacheAsync() =>
        RefreshWhatsAppUnreadUiAsync(requireForegroundCapture: false);

    internal async Task BootstrapWhatsAppCommandPanelAsync()
    {
        try
        {
            ClearStaleWhatsAppUnreadCache();
            await EnsureWhatsAppDiscoveryAsync().ConfigureAwait(false);
            await RefreshWhatsAppUnreadUiAsync(requireForegroundCapture: false).ConfigureAwait(false);

            var handle = ResolveWhatsAppHandleForOperations();
            if (handle <= 0)
                return;

            var chatName = ResolveFallbackWhatsAppChatName(handle);
            if (string.IsNullOrWhiteSpace(chatName))
                return;

            await _dispatcher.InvokeAsync(() =>
            {
                if (string.IsNullOrWhiteSpace(WhatsAppChatName) ||
                    WhatsAppChatName.Equals("WhatsApp", StringComparison.OrdinalIgnoreCase))
                {
                    WhatsAppChatName = chatName;
                    OnPropertyChanged(nameof(WhatsAppCommandPanelSubtitle));
                }
            });
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "WhatsApp command panel bootstrap failed");
        }
    }

    private async Task RefreshWhatsAppUnreadUiAsync(bool requireForegroundCapture, bool cacheOnly = false)
    {
        if (IsWhatsAppFetchRelayEnabled && requireForegroundCapture)
        {
            if (_cachedWhatsAppUnread is not null)
            {
                await _dispatcher.InvokeAsync(() =>
                {
                    WhatsAppPassiveMonitorStatus =
                        "Unread scan paused — Fetch-Webhook relay is using WhatsApp.";
                });
            }

            return;
        }

        var snapshot = await LoadWhatsAppUnreadSnapshotAsync(requireForegroundCapture, cacheOnly).ConfigureAwait(false);
        if (requireForegroundCapture)
        {
            if (ShouldRetainWhatsAppUnreadCache(snapshot))
                _cachedWhatsAppUnread = snapshot;
            else
                ClearStaleWhatsAppUnreadCache();
        }
        else if (cacheOnly && _cachedWhatsAppUnread is not null)
            snapshot = _cachedWhatsAppUnread;
        else if (ShouldRetainWhatsAppUnreadCache(snapshot))
            _cachedWhatsAppUnread = snapshot;

        var nowDisplay = DateTime.Now.ToString("HH:mm:ss");
        await _dispatcher.InvokeAsync(() =>
        {
            WhatsAppIncomingChats.Clear();
            foreach (var chat in snapshot.Chats)
                WhatsAppIncomingChats.Add(chat);

            WhatsAppPassiveMonitorStatus = snapshot.Chats.Any(c => c.UnreadCount > 0)
                ? BuildPassiveMonitorStatus(snapshot, nowDisplay)
                : snapshot.UnreadChatCount > 0
                    ? $"Last scan {nowDisplay} — {snapshot.UnreadChatCount} unread chat(s)" +
                      (requireForegroundCapture ? string.Empty : " (estimate — click Refresh for names)")
                    : !string.IsNullOrWhiteSpace(snapshot.Error)
                        ? $"Last scan {nowDisplay} — {snapshot.Error}"
                        : requireForegroundCapture
                            ? $"Last scan {nowDisplay} — no unread chats detected"
                            : $"Monitoring active — last scan {nowDisplay}, no unread chats";

            WhatsAppUnreadSummaryLine = BuildWhatsAppUnreadSummaryLine(snapshot, requireForegroundCapture);
            WhatsAppUnreadEmptyHint = BuildWhatsAppUnreadEmptyHint(snapshot);

            if (SelectedAppIsWhatsApp)
            {
                if (snapshot.UnreadChatCount > 0 || snapshot.Chats.Count > 0)
                {
                    SelectedAppContextDetail = BuildOverviewUnreadDetail(
                        snapshot.UnreadChatCount,
                        snapshot.DetailText,
                        snapshot.Chats);
                    SelectedAppInsights = $"Unread chats: {snapshot.UnreadChatCount}";
                }
                else if (requireForegroundCapture && !string.IsNullOrWhiteSpace(snapshot.Error))
                {
                    SelectedAppContextDetail = $"Unread chats: 0\n{snapshot.Error}";
                }
            }

            NotifyWhatsAppUnreadListUiChanged();
        });

        var clearedAwaiting = ReconcileAwaitingSenderRepliesFromChats(snapshot.Chats);
        if (IsWhatsAppAutoLoopEnabled)
        {
            if (clearedAwaiting)
                _ = TriggerWhatsAppAutoLoopAsync(force: true);
            else if (requireForegroundCapture)
                _ = TriggerWhatsAppAutoLoopAsync(force: true);
        }
    }

    internal WhatsAppUnreadUiSnapshot? GetCachedWhatsAppUnreadSnapshot() => _cachedWhatsAppUnread;

    internal async Task<WhatsAppUnreadUiSnapshot> LoadWhatsAppUnreadSnapshotAsync(
        bool requireForegroundCapture = false,
        bool cacheOnly = false)
    {
        if (cacheOnly)
        {
            return _cachedWhatsAppUnread ?? await LoadPassiveWhatsAppUnreadSnapshotAsync().ConfigureAwait(false);
        }

        if (!requireForegroundCapture)
        {
            if (_cachedWhatsAppUnread is not null && ShouldRetainWhatsAppUnreadCache(_cachedWhatsAppUnread))
                return _cachedWhatsAppUnread;

            return await LoadPassiveWhatsAppUnreadSnapshotAsync().ConfigureAwait(false);
        }

        await EnsureWhatsAppDiscoveryAsync().ConfigureAwait(false);

        var resolvedHandle = ResolveWhatsAppHandleForOperations();
        if (resolvedHandle <= 0)
        {
            return BuildWhatsAppHandleMissingSnapshot(requireForegroundCapture: true);
        }

        var scan = await _whatsAppSidebarScanner
            .ScanAsync(resolvedHandle, requireForegroundCapture)
            .ConfigureAwait(false);

        return BuildUnreadSnapshotFromScan(scan, resolvedHandle);
    }

    private async Task EnsureWhatsAppDiscoveryAsync()
    {
        await _discoveryEngine.DiscoverAsync().ConfigureAwait(false);
    }

    private WhatsAppUnreadUiSnapshot BuildWhatsAppHandleMissingSnapshot(bool requireForegroundCapture)
    {
        if (IsWhatsAppProcessRunning())
        {
            var estimate = _whatsAppSidebarScanner.EstimateUnreadFromNotifications();
            return new WhatsAppUnreadUiSnapshot
            {
                UnreadChatCount = Math.Max(0, estimate),
                Error = estimate > 0
                    ? "WhatsApp is running — click Refresh again to bind window and load chat names."
                    : "WhatsApp is running but winSpark could not bind its window — click Refresh or focus WhatsApp once."
            };
        }

        return new WhatsAppUnreadUiSnapshot
        {
            Error = "WhatsApp window not found — ensure WhatsApp Desktop is open."
        };
    }

    private async Task<WhatsAppUnreadUiSnapshot> LoadPassiveWhatsAppUnreadSnapshotAsync()
    {
        await EnsureWhatsAppDiscoveryAsync().ConfigureAwait(false);

        var resolvedHandle = ResolveWhatsAppHandleForOperations();
        if (resolvedHandle <= 0)
            return BuildWhatsAppHandleMissingSnapshot(requireForegroundCapture: false);

        var scan = await _whatsAppSidebarScanner
            .ScanAsync(resolvedHandle, requireForegroundCapture: false)
            .ConfigureAwait(false);

        return BuildUnreadSnapshotFromScan(scan, resolvedHandle, passiveEstimate: true);
    }

    private WhatsAppUnreadUiSnapshot BuildUnreadSnapshotFromScan(
        WhatsAppSidebarScanResult scan,
        long handle,
        bool passiveEstimate = false)
    {
        var chats = scan.Chats
            .Where(c => WhatsAppChatNameRules.IsLikelyChatName(c.ChatName))
            .Select(c => new UnreadChatItemViewModel
            {
                ChatName = c.ChatName,
                UnreadCount = c.UnreadCount,
                TimeDisplay = DateTime.Now.ToString("HH:mm"),
                ClickScreenX = c.ClickScreenX,
                ClickScreenY = c.ClickScreenY
            })
            .ToList();

        var unreadChatCount = scan.UnreadChatCount;
        if (unreadChatCount == 0 && chats.Count > 0)
            unreadChatCount = chats.Count(c => c.UnreadCount > 0);

        var titleUnread = GetWhatsAppTitleUnreadCount(handle);

        chats = ExcludeOpenConversationFromUnreadList(chats, handle);

        var authority = ResolveAuthoritativeUnreadChatCount(titleUnread, scan, chats);
        if (authority >= 0)
        {
            unreadChatCount = authority;
            if (chats.Count > authority)
                chats = chats.Take(authority).ToList();
        }
        else if (titleUnread > unreadChatCount)
        {
            unreadChatCount = titleUnread;
        }

        var namedUnread = chats.Count(c => c.UnreadCount > 0);
        if (unreadChatCount == 0 && namedUnread > 0)
            unreadChatCount = namedUnread;
        else if (unreadChatCount > 0 && namedUnread > 0 && namedUnread < unreadChatCount)
            unreadChatCount = namedUnread;
        else if (chats.Count == 0 && titleUnread == 0 &&
                 !scan.Source.Contains("GreenBadge", StringComparison.OrdinalIgnoreCase))
            unreadChatCount = 0;

        var detailText = BuildUnreadChatsDetailText(chats, unreadChatCount);
        namedUnread = chats.Count(c => c.UnreadCount > 0);
        string? error = null;
        if (!string.IsNullOrWhiteSpace(scan.FailureReason))
        {
            error = scan.FailureReason;
        }
        else if (namedUnread == 0 && unreadChatCount > 0)
        {
            error = "Unread chats detected — keep the WhatsApp chat list visible in the sidebar and click Refresh again.";
        }

        return new WhatsAppUnreadUiSnapshot
        {
            UnreadChatCount = unreadChatCount,
            Chats = chats,
            DetailText = detailText,
            Error = error
        };
    }

    private static string BuildWhatsAppUnreadSummaryLine(WhatsAppUnreadUiSnapshot snapshot, bool requireForegroundCapture)
    {
        if (snapshot.Chats.Any(c => c.UnreadCount > 0))
        {
            return BuildOverviewUnreadDetail(
                snapshot.UnreadChatCount,
                snapshot.DetailText,
                snapshot.Chats);
        }

        if (snapshot.UnreadChatCount > 0)
            return $"Unread chats: {snapshot.UnreadChatCount} (estimate — click Refresh for chat names)";

        if (!string.IsNullOrWhiteSpace(snapshot.Error))
        {
            if (snapshot.Error.Contains("bind", StringComparison.OrdinalIgnoreCase) ||
                snapshot.Error.Contains("Refresh", StringComparison.OrdinalIgnoreCase) ||
                snapshot.Error.Contains("cached scan", StringComparison.OrdinalIgnoreCase))
            {
                return snapshot.UnreadChatCount > 0
                    ? $"Unread estimate: {snapshot.UnreadChatCount} — click Refresh incoming list to load chat names"
                    : snapshot.Error;
            }

            return snapshot.Error;
        }

        return requireForegroundCapture
            ? "No unread chats detected"
            : "WhatsApp ready — click Refresh incoming list to scan sidebar";
    }

    private static string BuildWhatsAppUnreadEmptyHint(WhatsAppUnreadUiSnapshot snapshot)
    {
        if (snapshot.UnreadChatCount > 0 && snapshot.Chats.Count == 0)
        {
            return $"{snapshot.UnreadChatCount} unread chat(s) detected.\n" +
                   "Click Refresh incoming list once to load chat names (brief WhatsApp focus), " +
                   "then Switch chat → Analyze Conversation.";
        }

        return "1. Click Refresh incoming list to scan unread chats (one brief WhatsApp focus).\n" +
               "2. Switch to a chat from the list, or open one in WhatsApp.\n" +
               "3. Click Analyze Conversation to capture the latest message and draft a reply.";
    }

    private long ResolveWhatsAppHandleForOperations()
    {
        if (_pinnedWhatsAppOperationsHandle > 0)
        {
            var pinned = _whatsAppSidebarScanner.ResolveWhatsAppHandle(_pinnedWhatsAppOperationsHandle);
            if (pinned > 0 && IsBoundWhatsAppHandle(pinned))
                return pinned;

            _pinnedWhatsAppOperationsHandle = 0;
        }

        if (SelectedWindow is { Handle: > 0 } selected &&
            IsWhatsAppObservationTarget(selected.ProcessName, selected.Title))
        {
            var fromSelected = _whatsAppSidebarScanner.ResolveWhatsAppHandle(selected.Handle);
            if (fromSelected > 0)
            {
                _pinnedWhatsAppOperationsHandle = fromSelected;
                return fromSelected;
            }
        }

        var preferred = TryGetPreferredWhatsAppWindowHandle();
        if (preferred > 0)
        {
            var fromPreferred = _whatsAppSidebarScanner.ResolveWhatsAppHandle(preferred);
            if (fromPreferred > 0)
            {
                _pinnedWhatsAppOperationsHandle = fromPreferred;
                return fromPreferred;
            }
        }

        var resolved = _whatsAppSidebarScanner.ResolveWhatsAppHandle(null);
        if (resolved > 0)
        {
            _pinnedWhatsAppOperationsHandle = resolved;
            return resolved;
        }

        return TryGetDiscoveryWhatsAppHandleFallback();
    }

    private bool IsBoundWhatsAppHandle(long handle)
    {
        if (handle <= 0)
            return false;

        var fromActive = ActiveWindows.FirstOrDefault(w => w.Handle == handle);
        if (fromActive is not null)
            return IsWhatsAppObservationTarget(fromActive.ProcessName, fromActive.Title);

        var fromSelected = SelectedApplicationWindows.FirstOrDefault(w => w.Handle == handle);
        if (fromSelected is not null)
            return IsWhatsAppObservationTarget(fromSelected.ProcessName, fromSelected.Title);

        var snapshot = _discoveryEngine.CurrentSnapshot;
        var fromSnapshot = snapshot?.Windows.FirstOrDefault(w => w.Handle == handle);
        return fromSnapshot is not null &&
               IsWhatsAppObservationTarget(fromSnapshot.ProcessName, fromSnapshot.Title);
    }

    private long TryGetDiscoveryWhatsAppHandleFallback()
    {
        var snapshot = _discoveryEngine.CurrentSnapshot;
        if (snapshot is null)
            return 0;

        foreach (var window in snapshot.Windows
                     .Where(w => w.Handle > 0 &&
                                 IsWhatsAppObservationTarget(w.ProcessName, w.Title))
                     .OrderByDescending(w => w.IsActive)
                     .ThenByDescending(w => WhatsAppWindowTitles.ScoreChatWindow(w.Title)))
        {
            var resolved = _whatsAppSidebarScanner.ResolveWhatsAppHandle(window.Handle);
            if (resolved > 0)
                return resolved;
        }

        return 0;
    }

    private static bool ShouldRetainWhatsAppUnreadCache(WhatsAppUnreadUiSnapshot snapshot)
    {
        if (!string.IsNullOrWhiteSpace(snapshot.Error) &&
            snapshot.Error.Contains("not found", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return snapshot.Chats.Count > 0;
    }

    private void ClearStaleWhatsAppUnreadCache()
    {
        if (_cachedWhatsAppUnread is null)
            return;

        if (!ShouldRetainWhatsAppUnreadCache(_cachedWhatsAppUnread))
            _cachedWhatsAppUnread = null;
    }

    private long TryGetPreferredWhatsAppWindowHandle()
    {
        var candidates = new List<long>();

        if (SelectedWindow is { } selected &&
            selected.Handle > 0 &&
            IsWhatsAppObservationTarget(selected.ProcessName, selected.Title))
        {
            candidates.Add(selected.Handle);
        }

        candidates.AddRange(SelectedApplicationWindows
            .Where(w => w.Handle > 0 &&
                        IsWhatsAppObservationTarget(w.ProcessName, w.Title))
            .OrderByDescending(w => w.IsActive)
            .ThenByDescending(w => WhatsAppWindowTitles.ScoreChatWindow(w.Title))
            .Select(w => w.Handle));

        var snapshot = _discoveryEngine.CurrentSnapshot;
        if (snapshot is not null)
        {
            candidates.AddRange(snapshot.Windows
                .Where(w => w.Handle > 0 &&
                            IsWhatsAppObservationTarget(w.ProcessName, w.Title))
                .OrderByDescending(w => w.IsActive)
                .ThenByDescending(w => WhatsAppWindowTitles.ScoreChatWindow(w.Title))
                .Select(w => w.Handle));
        }

        foreach (var handle in candidates.Distinct())
        {
            var resolved = _whatsAppSidebarScanner.ResolveWhatsAppHandle(handle);
            if (resolved > 0)
                return resolved;
        }

        return 0;
    }

    internal static string BuildOverviewUnreadDetail(int unreadChatCount, string? detailText, IReadOnlyList<UnreadChatItemViewModel> chats)
    {
        var lines = new List<string>();
        if (!string.IsNullOrWhiteSpace(detailText))
            lines.Add(detailText);
        else if (chats.Count > 0)
            lines.Add(string.Join('\n', chats.Where(c => c.UnreadCount > 0).Select(c => $"• {c.ChatName} ({c.UnreadCount})")));

        return $"Unread chats: {unreadChatCount}" +
               (lines.Count > 0 ? $"\n{string.Join('\n', lines)}" : string.Empty);
    }

    private static string BuildPassiveMonitorStatus(WhatsAppUnreadUiSnapshot snapshot, string nowDisplay)
    {
        var named = snapshot.Chats.Where(c => c.UnreadCount > 0).ToList();
        var chatCount = named.Count > 0 ? named.Count : snapshot.UnreadChatCount;
        var messageTotal = named.Count > 0 ? named.Sum(c => c.UnreadCount) : snapshot.UnreadChatCount;
        var status = $"Last scan {nowDisplay} — {chatCount} unread chat(s)";
        if (named.Count > 0 && messageTotal > chatCount)
            status += $" ({messageTotal} messages)";
        return status;
    }

    private static string BuildUnreadChatsDetailText(IReadOnlyList<UnreadChatItemViewModel> chats, int unreadChatCount)
    {
        return string.Join("\n", chats
            .Where(c => c.UnreadCount > 0 && !c.ChatName.Contains("more not visible", StringComparison.OrdinalIgnoreCase))
            .Select(c => $"• {c.ChatName} ({c.UnreadCount})"));
    }

    private List<UnreadChatItemViewModel> ExcludeOpenConversationFromUnreadList(
        List<UnreadChatItemViewModel> chats,
        long handle)
    {
        var openNames = CollectOpenConversationNames(handle);
        if (openNames.Count == 0)
            return chats;

        return chats
            .Where(c => !openNames.Any(open => ChatNamesMatch(c.ChatName, open)))
            .ToList();
    }

    private HashSet<string> CollectOpenConversationNames(long handle)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void Add(string? name)
        {
            if (string.IsNullOrWhiteSpace(name) ||
                name.Equals("WhatsApp", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            names.Add(name.Trim());
        }

        Add(ResolveOpenChatName(handle));
        Add(WhatsAppChatName);
        Add(GetCurrentWhatsAppChatId());

        return names;
    }

    private static int ResolveAuthoritativeUnreadChatCount(
        int titleUnread,
        WhatsAppSidebarScanResult scan,
        IReadOnlyList<UnreadChatItemViewModel> chats)
    {
        var candidates = new List<int>();
        if (titleUnread > 0)
            candidates.Add(titleUnread);
        if (scan.UnreadChatCount > 0)
            candidates.Add(scan.UnreadChatCount);
        if (chats.Count > 0)
            candidates.Add(chats.Count);

        if (candidates.Count == 0)
            return -1;

        if (scan.Source.Contains("GreenBadge", StringComparison.OrdinalIgnoreCase))
            return candidates.Max();

        return titleUnread > 0 ? titleUnread : candidates.Max();
    }

    private int GetWhatsAppTitleUnreadCount(long handle)
    {
        var best = 0;
        foreach (var title in EnumerateWhatsAppWindowTitles(handle))
        {
            var count = CommunicationWindowParser.ExtractUnreadCount(title);
            if (count > best)
                best = count;
        }

        return best;
    }

    private IEnumerable<string> EnumerateWhatsAppWindowTitles(long handle)
    {
        if (handle <= 0)
            yield break;

        foreach (var window in ActiveWindows.Where(w => w.Handle == handle))
            yield return window.Title;

        foreach (var window in SelectedApplicationWindows.Where(w => w.Handle == handle))
            yield return window.Title;

        var snapshot = _discoveryEngine.CurrentSnapshot;
        if (snapshot is not null)
        {
            foreach (var window in snapshot.Windows.Where(w => w.Handle == handle))
                yield return window.Title;
        }
    }

    private string? ResolveOpenChatName(long handle) => ResolveFallbackWhatsAppChatName(handle);

    private static bool HasDisplayableUnreadRows(IReadOnlyList<UnreadChatItemViewModel> chats) =>
        chats.Any(c => c.UnreadCount > 0 &&
                       !string.IsNullOrWhiteSpace(c.ChatName) &&
                       !c.ChatName.Contains("more not visible", StringComparison.OrdinalIgnoreCase));

    private string? ResolveFallbackWhatsAppChatName(long handle)
    {
        if (!string.IsNullOrWhiteSpace(WhatsAppChatName) &&
            !WhatsAppChatName.Equals("WhatsApp", StringComparison.OrdinalIgnoreCase))
            return WhatsAppChatName;

        var title = SelectedApplicationWindows
            .Where(w => w.Handle > 0 && IsWhatsAppObservationTarget(w.ProcessName, w.Title))
            .OrderByDescending(w => w.IsActive)
            .ThenByDescending(w => WhatsAppWindowTitles.ScoreChatWindow(w.Title))
            .Select(w => w.Title)
            .FirstOrDefault(t => !string.IsNullOrWhiteSpace(t));

        if (string.IsNullOrWhiteSpace(title))
        {
            var snapshot = _discoveryEngine.CurrentSnapshot;
            title = snapshot?.Windows
                .Where(w => w.Handle == handle || IsWhatsAppObservationTarget(w.ProcessName, w.Title))
                .OrderByDescending(w => w.IsActive)
                .ThenByDescending(w => WhatsAppWindowTitles.ScoreChatWindow(w.Title))
                .Select(w => w.Title)
                .FirstOrDefault(t => !string.IsNullOrWhiteSpace(t));
        }

        if (string.IsNullOrWhiteSpace(title))
            return null;

        var chat = CommunicationWindowParser.ExtractConversationTitle(title, "- WhatsApp");
        if (string.IsNullOrWhiteSpace(chat) || chat.Equals("WhatsApp", StringComparison.OrdinalIgnoreCase))
            return null;

        return chat;
    }

    private bool IsWhatsAppProcessRunning()
    {
        if (SelectedAppIsWhatsApp)
            return true;

        if (SelectedWindow is { } selected &&
            IsWhatsAppObservationTarget(selected.ProcessName, selected.Title))
        {
            return true;
        }

        if (Applications.Any(a => IsWhatsAppObservationTarget(a.ProcessName, null)))
            return true;

        var snapshot = _discoveryEngine.CurrentSnapshot;
        if (snapshot?.Windows.Any(w =>
                w.Handle > 0 &&
                IsWhatsAppObservationTarget(w.ProcessName, w.Title)) == true)
        {
            return true;
        }

        return ResolveWhatsAppHandleForOperations() > 0;
    }

    internal static bool IsWhatsAppNotification(Domain.Entities.NotificationEntity notification)
    {
        if (notification.ApplicationName.Contains("whatsapp", StringComparison.OrdinalIgnoreCase))
            return true;

        if (notification.AppUserModelId.Contains("whatsapp", StringComparison.OrdinalIgnoreCase))
            return true;

        return notification.Title.Contains("WhatsApp", StringComparison.OrdinalIgnoreCase);
    }

    private sealed class WhatsAppForegroundScanScope : IDisposable
    {
        private readonly MainViewModel _owner;
        private int _disposed;

        public WhatsAppForegroundScanScope(MainViewModel owner) => _owner = owner;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
                return;

            _owner.EndWhatsAppForegroundScanSuppression();
        }
    }
}

internal sealed class WhatsAppUnreadUiSnapshot
{
    public int UnreadChatCount { get; init; }
    public List<UnreadChatItemViewModel> Chats { get; init; } = [];
    public string DetailText { get; init; } = string.Empty;
    public string? Error { get; init; }
}
