using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinSpark.AI.Agents.Communication;
using WinSpark.Domain.Constants;
using Microsoft.Extensions.Logging;
using WinSpark.Domain.Enums;
using WinSpark.Domain.Interfaces.Agents;
using WinSpark.Domain.Interfaces.Repositories;
using WinSpark.Domain.Models.Agents;
using WinSpark.Domain.Models.Automation;
using WinSpark.Domain.Models.Communication;
using WinSpark.Domain.Utilities;

namespace WinSpark.App.ViewModels;

public partial class MainViewModel
{
    private IApplicationAgentManager _appIntelAgentManager = null!;
    private ICommunicationAgentManager _appIntelCommManager = null!;
    private IWorkflowDetectionEngine _appIntelWorkflowEngine = null!;
    private ISettingsRepository _appIntelSettings = null!;

    [ObservableProperty] private string _selectedAppStatus = "—";
    [ObservableProperty] private string _selectedAppRunningTime = "Information currently unavailable";
    [ObservableProperty] private string _selectedAppContext = "Select an application from the left panel.";
    [ObservableProperty] private string _selectedAppInsights = "Information currently unavailable";
    [ObservableProperty] private string _selectedAppApplicationType = "—";
    [ObservableProperty] private string _selectedAppBusinessPurpose = "—";
    [ObservableProperty] private double _selectedAppIntelligenceConfidence;
    [ObservableProperty] private string _selectedAppDomain = "Information currently unavailable";
    [ObservableProperty] private string _selectedAppUrl = "URL unavailable";
    [ObservableProperty] private string _selectedAppContextDetail = string.Empty;
    [ObservableProperty] private string _selectedAppAgentName = "—";
    [ObservableProperty] private bool _selectedAppHasAgent;
    [ObservableProperty] private bool _selectedAppIsCommunication;
    [ObservableProperty] private bool _whatsappDeepContextEnabled;
    [ObservableProperty] private string _whatsappPrivacyNotice = "WhatsApp message content is not read by default. Enable Deep Context Access only if you accept privacy implications.";
    [ObservableProperty] private string _whatsAppPrivacyStatus = string.Empty;

    public ObservableCollection<EventItemViewModel> SelectedAppEvents { get; } = [];

    private void InitializeApplicationIntelligence(
        IApplicationAgentManager agentManager,
        ICommunicationAgentManager communicationManager,
        IWorkflowDetectionEngine workflowEngine,
        ISettingsRepository settingsRepository)
    {
        _appIntelAgentManager = agentManager;
        _appIntelCommManager = communicationManager;
        _appIntelWorkflowEngine = workflowEngine;
        _appIntelSettings = settingsRepository;
    }

    private async Task InitializeApplicationIntelligenceAsync()
    {
        var deep = await _appIntelSettings.GetValueAsync(WinSparkConstants.SettingsWhatsAppDeepContextAccess).ConfigureAwait(false);
        await _dispatcher.InvokeAsync(() =>
        {
            WhatsappDeepContextEnabled = string.IsNullOrWhiteSpace(deep) ||
                                         string.Equals(deep, "true", StringComparison.OrdinalIgnoreCase);
            UpdateWhatsAppPrivacyNotice();
        });
    }

    private void UpdateWhatsAppPrivacyNotice()
    {
        WhatsappPrivacyNotice = WhatsappDeepContextEnabled
            ? "Deep Context enabled — connector reads chat via UI Automation. Auto-send is off; approved rules can insert/send via Connectors."
            : "WhatsApp message content is not read. Enable Deep Context to use the WhatsApp connector (read/insert/send with approval).";
    }

    [RelayCommand]
    private async Task SaveWhatsAppPrivacySettingsAsync()
    {
        await _appIntelSettings.SetValueAsync(WinSparkConstants.SettingsWhatsAppDeepContextAccess,
            WhatsappDeepContextEnabled ? "true" : "false").ConfigureAwait(false);

        await _dispatcher.InvokeAsync(() =>
        {
            UpdateWhatsAppPrivacyNotice();
            WhatsAppPrivacyStatus = $"Saved at {DateTime.Now:HH:mm:ss} — deep context {(WhatsappDeepContextEnabled ? "ON" : "OFF")}.";
        });

        if (SelectedApplication is not null && SelectedAppIsCommunication)
            await RefreshApplicationIntelligenceAsync().ConfigureAwait(false);

        await RefreshCommunicationMessagesAsync().ConfigureAwait(false);
        await ExtractActiveCommunicationContextCoreAsync().ConfigureAwait(false);
        await _dispatcher.InvokeAsync(() =>
            CommunicationsStatus = $"Privacy updated at {DateTime.Now:HH:mm:ss}. Messages refreshed.");
    }

    private async Task RefreshApplicationIntelligenceDebouncedAsync(bool force = false)
    {
        if (!force && !await _appIntelRefreshLock.WaitAsync(0).ConfigureAwait(false))
            return;

        if (force)
            await _appIntelRefreshLock.WaitAsync().ConfigureAwait(false);

        try
        {
            await RefreshApplicationIntelligenceAsync().ConfigureAwait(false);
        }
        finally
        {
            _appIntelRefreshLock.Release();
        }
    }

    [RelayCommand]
    private Task RefreshApplicationIntelligenceAsync() => RefreshApplicationIntelligenceCoreAsync();

    private async Task RefreshApplicationIntelligenceCoreAsync()
    {
        try
        {
            await RefreshApplicationIntelligenceCoreInternalAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Application intelligence refresh failed");
        }
    }

    private async Task RefreshApplicationIntelligenceCoreInternalAsync()
    {
        if (SelectedApplication is null)
        {
            await _dispatcher.InvokeAsync(() =>
            {
                SelectedAppStatus = "—";
                SelectedAppRunningTime = "Information currently unavailable";
                SelectedAppContext = "Select an application from the left panel.";
                SelectedAppInsights = "Information currently unavailable";
                SelectedAppApplicationType = "—";
                SelectedAppBusinessPurpose = "—";
                SelectedAppIntelligenceConfidence = 0;
                SelectedAppDomain = "Information currently unavailable";
                SelectedAppUrl = "URL unavailable";
                SelectedAppContextDetail = string.Empty;
                SelectedAppAgentName = "—";
                SelectedAppHasAgent = false;
                SelectedAppIsCommunication = false;
                SelectedAppIsWhatsApp = false;
                ShowAdvancedPlatformTabs = false;
                ClearSelectedAppCollections();
            });
            return;
        }

        var processName = SelectedApplication.ProcessName;
        var capturedProcess = processName;
        var activeTitle = SelectedApplication.Windows.FirstOrDefault(w => w.IsActive)?.Title
                          ?? SelectedApplication.Windows.FirstOrDefault()?.Title;
        var desktopIntel = await _desktopContextService.AnalyzeApplicationAsync(processName, activeTitle).ConfigureAwait(false);
        var appAgent = _appIntelAgentManager.GetAgentForProcess(processName);
        var commAgent = _appIntelCommManager.GetAgentForProcess(processName);

        string contextText;
        string insightsText;
        string domain = "Information currently unavailable";
        string url = "URL unavailable";
        string? whatsAppOverviewDetail = null;
        ConversationContext? commContext = null;
        var unread = 0;
        var unreadChatsDetail = string.Empty;

        if (commAgent is not null)
        {
            commContext = await _appIntelCommManager.ExtractContextForProcessAsync(processName).ConfigureAwait(false);
            contextText = commContext?.Summary ?? "Information currently unavailable";

            var insights = await commAgent.GetInsightsAsync().ConfigureAwait(false);

            if (IsWhatsAppAppContext(processName, activeTitle))
            {
                var deep = await _appIntelSettings.GetValueAsync(WinSparkConstants.SettingsWhatsAppDeepContextAccess).ConfigureAwait(false);
                var deepEnabled = string.Equals(deep, "true", StringComparison.OrdinalIgnoreCase);

                var lastTitleEvent = Events
                    .Where(e => IsWhatsAppRelatedEvent(e))
                    .Where(e => e.EventType == EventTypeKind.WindowTitleChanged)
                    .OrderByDescending(e => e.OccurredAtUtc)
                    .FirstOrDefault();
                var lastWhatsAppEvent = Events
                    .Where(e => IsWhatsAppRelatedEvent(e))
                    .OrderByDescending(e => e.OccurredAtUtc)
                    .FirstOrDefault();

                var titleSource = lastTitleEvent?.WindowTitle ?? activeTitle ?? string.Empty;
                var activeChat = CommunicationWindowParser.ExtractConversationTitle(titleSource, "- WhatsApp");
                if (string.IsNullOrWhiteSpace(activeChat) ||
                    activeChat.Equals("WhatsApp", StringComparison.OrdinalIgnoreCase))
                    activeChat = commContext?.ConversationTitle ?? "—";
                if (activeChat is "—" or "WhatsApp" &&
                    !string.IsNullOrWhiteSpace(commContext?.ConversationTitle) &&
                    !commContext.ConversationTitle.Equals("WhatsApp", StringComparison.OrdinalIgnoreCase))
                    activeChat = commContext.ConversationTitle;

                var unreadChatsDetailLocal = string.Empty;
                var connectorUnreadResolved = false;

                if (IsWhatsAppAppContext(processName, activeTitle))
                {
                    var sidebarUnread = GetCachedWhatsAppUnreadSnapshot();
                    if (sidebarUnread is not null &&
                        (sidebarUnread.UnreadChatCount > 0 || sidebarUnread.Chats.Count > 0))
                    {
                        unread = sidebarUnread.UnreadChatCount > 0
                            ? sidebarUnread.UnreadChatCount
                            : sidebarUnread.Chats.Count(c => c.UnreadCount > 0);

                        if (!string.IsNullOrWhiteSpace(sidebarUnread.DetailText))
                        {
                            unreadChatsDetailLocal = sidebarUnread.DetailText;
                            unreadChatsDetail = unreadChatsDetailLocal;
                        }

                        connectorUnreadResolved = unread > 0;
                    }
                }

                if (!connectorUnreadResolved &&
                    _connectorRegistry.GetConnector(WinSparkConstants.WhatsAppConnectorId) is { } waConnector &&
                    !IsWhatsAppForegroundScanActive)
                {
                    try
                    {
                        var state = await waConnector.GetStateAsync().ConfigureAwait(false);
                        if (state.Properties.TryGetValue("UnreadChatCount", out var unreadChatText) &&
                            int.TryParse(unreadChatText, out var unreadChatCount) &&
                            unreadChatCount > 0)
                        {
                            unread = unreadChatCount;
                            connectorUnreadResolved = true;
                        }

                        if (state.Properties.TryGetValue("UnreadChats", out var unreadChats) &&
                            !string.IsNullOrWhiteSpace(unreadChats))
                        {
                            unreadChatsDetailLocal = unreadChats;
                            unreadChatsDetail = unreadChatsDetailLocal;

                            if (!connectorUnreadResolved)
                            {
                                var parsedCount = CountUnreadChatsFromDetail(unreadChatsDetailLocal);
                                if (parsedCount > 0)
                                {
                                    unread = parsedCount;
                                    connectorUnreadResolved = true;
                                }
                            }
                        }

                        if (state.Properties.TryGetValue("ConversationTitle", out var connectorChat) &&
                            !string.IsNullOrWhiteSpace(connectorChat) &&
                            !connectorChat.Equals("WhatsApp", StringComparison.OrdinalIgnoreCase))
                            activeChat = connectorChat;
                    }
                    catch
                    {
                        // Keep event/title-derived values.
                    }
                }

                if (!connectorUnreadResolved)
                {
                    unread = Math.Max(insights.UnreadMessageCount, commContext?.UnreadCount ?? 0);
                    if (unread == 0 && !string.IsNullOrWhiteSpace(titleSource))
                        unread = CommunicationWindowParser.ExtractUnreadCount(titleSource);
                    if (unread == 0 && !string.IsNullOrWhiteSpace(activeTitle))
                        unread = CommunicationWindowParser.ExtractUnreadCount(activeTitle);
                }

                contextText = $"Active Chat: {activeChat}";
                if (!deepEnabled)
                    contextText += " [Privacy: message content not read]";

                var lastActivity = lastWhatsAppEvent is not null
                    ? lastWhatsAppEvent.OccurredAtUtc.ToLocalTime().ToString("g")
                    : "—";
                whatsAppOverviewDetail = $"Last Activity: {lastActivity} | Unread chats: {unread}";
                if (!string.IsNullOrWhiteSpace(unreadChatsDetailLocal))
                {
                    unreadChatsDetail = unreadChatsDetailLocal;
                    whatsAppOverviewDetail += $"\n{unreadChatsDetailLocal}";
                }
                insightsText = $"Unread chats: {unread}; Priority: {insights.PriorityScore:P0}";
                domain = "Active chat";
                url = activeChat;
            }
            else
            {
                domain = "Active chat";
                url = ResolveCommunicationDetail(commContext, activeTitle, processName);
                insightsText = BuildCommunicationInsightsText(commContext, insights, processName);
            }
        }
        else if (appAgent is not null)
        {
            var appContext = await _appIntelAgentManager.ExtractContextForProcessAsync(processName).ConfigureAwait(false);
            contextText = appContext?.Summary ?? "Information currently unavailable";

            if (appContext?.Properties.TryGetValue("domain", out var d) == true && !string.IsNullOrEmpty(d))
            {
                domain = d;
                url = d;
            }

            if (appContext?.Properties.TryGetValue("page", out var page) == true)
                insightsText = $"Active page: {page}";
            else if (appContext?.Properties.TryGetValue("currentFolder", out var folder) == true)
                insightsText = $"Current folder: {folder}";
            else if (appContext?.Properties.TryGetValue("activeDocument", out var doc) == true)
                insightsText = $"Active document: {doc}";
            else
                insightsText = "Information currently unavailable";
        }
        else
        {
            contextText = $"No specialized agent for {SelectedApplication.FriendlyName}. Window metadata available.";
            insightsText = "Information currently unavailable";
        }

        var events = Events
            .Where(e => EventMatchesApp(e, processName, activeTitle))
            .Take(25)
            .ToList();

        var earliestStart = SelectedApplication.Windows
            .Where(w => w.StartTimeUtc.HasValue)
            .Select(w => w.StartTimeUtc!.Value)
            .DefaultIfEmpty()
            .Min();

        if (earliestStart == default)
            earliestStart = TryGetProcessStartTimeUtc(SelectedApplication.Windows.FirstOrDefault()?.ProcessId) ?? default;

        var runningTime = earliestStart != default
            ? FormatRunningTime(DateTime.UtcNow - earliestStart)
            : IsWhatsAppAppContext(processName, activeTitle)
                ? "Running"
                : "Information currently unavailable";

        var status = SelectedApplication.HasActiveWindow ? "Active" : "Running";

        await _dispatcher.InvokeAsync(() =>
        {
            if (SelectedApplication is null ||
                !string.Equals(SelectedApplication.ProcessName, capturedProcess, StringComparison.OrdinalIgnoreCase))
                return;

            SelectedAppStatus = status;
            SelectedAppRunningTime = runningTime;
            SelectedAppContext = contextText;
            SelectedAppInsights = insightsText;
            SelectedAppApplicationType = string.IsNullOrWhiteSpace(desktopIntel.ApplicationType) ? "—" : desktopIntel.ApplicationType;
            SelectedAppBusinessPurpose = string.IsNullOrWhiteSpace(desktopIntel.BusinessPurpose) ? "—" : desktopIntel.BusinessPurpose;
            SelectedAppIntelligenceConfidence = desktopIntel.Confidence;
            if (commAgent is null &&
                !string.IsNullOrWhiteSpace(desktopIntel.Summary) &&
                desktopIntel.UsedAiProvider)
                SelectedAppContext = desktopIntel.Summary;
            SelectedAppDomain = domain;
            SelectedAppUrl = url;
            SelectedAppContextDetail = whatsAppOverviewDetail ?? FormatContextDetail(commAgent is not null, url);
            SelectedAppAgentName = commAgent?.DisplayName ?? appAgent?.DisplayName ?? "None";
            SelectedAppHasAgent = appAgent is not null || commAgent is not null;
                SelectedAppIsCommunication = commAgent is not null;
                UpdateWhatsAppSelectionState(
                    processName,
                    SelectedApplication?.Windows
                        .Where(w => IsWhatsAppObservationTarget(w.ProcessName, w.Title))
                        .OrderByDescending(w => w.IsActive)
                        .ThenByDescending(w => WhatsAppWindowTitles.ScoreChatWindow(w.Title))
                        .Select(w => w.Title)
                        .FirstOrDefault(t => !string.IsNullOrWhiteSpace(t))
                        ?? SelectedWindow?.Title);

            SelectedAppEvents.Clear();
            foreach (var e in events) SelectedAppEvents.Add(e);

        });
    }

    private void ClearSelectedAppCollections()
    {
        SelectedAppEvents.Clear();
    }

    private static string NormalizeProcessBase(string processName)
    {
        return processName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            ? processName[..^4]
            : processName;
    }

    private static string FormatRunningTime(TimeSpan elapsed)
    {
        if (elapsed.TotalMinutes < 1) return $"{elapsed.Seconds}s";
        if (elapsed.TotalHours < 1) return $"{elapsed.Minutes}m {elapsed.Seconds}s";
        return $"{(int)elapsed.TotalHours}h {elapsed.Minutes}m";
    }

    private string ResolveCommunicationDetail(ConversationContext? commContext, string? activeTitle, string processName)
    {
        var detail = commContext?.ConversationTitle;
        if (string.IsNullOrWhiteSpace(detail))
            detail = commContext?.WindowTitle;
        if (string.IsNullOrWhiteSpace(detail))
            detail = activeTitle;

        if (string.IsNullOrWhiteSpace(detail) && IsWhatsAppAppContext(processName, null))
        {
            var lastTitleEvent = Events
                .Where(e => IsWhatsAppRelatedEvent(e) && e.EventType == EventTypeKind.WindowTitleChanged)
                .OrderByDescending(e => e.OccurredAtUtc)
                .FirstOrDefault();
            if (lastTitleEvent is not null)
                detail = lastTitleEvent.WindowTitle;
        }

        return string.IsNullOrWhiteSpace(detail) ? "—" : detail;
    }

    private string BuildCommunicationInsightsText(
        ConversationContext? commContext,
        CommunicationInsights insights,
        string processName)
    {
        if (insights.Highlights.Count > 0)
            return string.Join("; ", insights.Highlights);

        var parts = new List<string>();
        if (commContext is not null && !string.IsNullOrWhiteSpace(commContext.ConversationTitle))
            parts.Add($"Chat: {commContext.ConversationTitle}");

        parts.Add($"Unread: {insights.UnreadMessageCount}");
        parts.Add($"Priority: {insights.PriorityScore:P0}");

        if (IsWhatsAppAppContext(processName, null))
        {
            var titleChanges = Events.Count(e =>
                IsWhatsAppRelatedEvent(e) && e.EventType == EventTypeKind.WindowTitleChanged);
            if (titleChanges > 0)
                parts.Add($"Chat switches: {titleChanges}");
        }

        return string.Join("; ", parts);
    }

    private bool EventMatchesApp(EventItemViewModel e, string processName, string? activeTitle)
    {
        if (e.ProcessName.Equals(processName, StringComparison.OrdinalIgnoreCase))
            return true;

        if (IsWhatsAppAppContext(processName, activeTitle))
            return IsWhatsAppRelatedEvent(e);

        var baseName = NormalizeProcessBase(processName);
        return e.ProcessName.Contains(baseName, StringComparison.OrdinalIgnoreCase);
    }

    private bool IsWhatsAppAppContext(string? processName, string? activeTitle) =>
        SelectedAppIsWhatsApp ||
        IsWhatsAppObservationTarget(processName, activeTitle) ||
        IsWhatsAppProcess(processName);

    private static bool IsWhatsAppRelatedEvent(EventItemViewModel e) =>
        IsWhatsAppObservationTarget(e.ProcessName, e.WindowTitle);

    private static bool IsWhatsAppProcess(string? processName) =>
        !string.IsNullOrWhiteSpace(processName) &&
        processName.Contains("whatsapp", StringComparison.OrdinalIgnoreCase);

    private static int CountUnreadChatsFromDetail(string unreadChatsDetail)
    {
        var count = 0;
        foreach (var line in unreadChatsDetail.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var trimmed = line.Trim().TrimStart('•').Trim();
            if (trimmed.Contains("more not visible", StringComparison.OrdinalIgnoreCase))
            {
                var digits = new string(trimmed.Where(char.IsDigit).ToArray());
                if (int.TryParse(digits, out var hidden) && hidden > 0)
                    count += hidden;
                continue;
            }

            var open = trimmed.LastIndexOf('(');
            var close = trimmed.LastIndexOf(')');
            if (open > 0 && close > open)
                count++;
        }

        return count;
    }

    private bool IsWhatsAppSelected() =>
        SelectedApplication is not null &&
        IsWhatsAppAppContext(SelectedApplication.ProcessName, SelectedWindow?.Title);

    private static DateTime? TryGetProcessStartTimeUtc(int? processId)
    {
        if (processId is not > 0)
            return null;

        try
        {
            using var process = Process.GetProcessById(processId.Value);
            return process.StartTime.ToUniversalTime();
        }
        catch
        {
            return null;
        }
    }

    private static string FormatContextDetail(bool isCommunication, string detail)
    {
        if (string.IsNullOrWhiteSpace(detail) || detail is "URL unavailable" or "—")
            return string.Empty;

        return isCommunication ? $"Chat: {detail}" : $"URL: {detail}";
    }
}
