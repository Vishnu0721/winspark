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
    public ObservableCollection<AgentRecommendationItemViewModel> SelectedAppRecommendations { get; } = [];
    public ObservableCollection<DraftAutomationItemViewModel> SelectedAppSuggestedAutomations { get; } = [];
    public ObservableCollection<RuleItemViewModel> SelectedAppApprovedRules { get; } = [];
    public ObservableCollection<AuditItemViewModel> SelectedAppExecutionHistory { get; } = [];
    public ObservableCollection<WorkflowItemViewModel> SelectedAppWorkflows { get; } = [];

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
            WhatsappDeepContextEnabled = string.Equals(deep, "true", StringComparison.OrdinalIgnoreCase);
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

        if (commAgent is not null)
        {
            commContext = await _appIntelCommManager.ExtractContextForProcessAsync(processName).ConfigureAwait(false);
            contextText = commContext?.Summary ?? "Information currently unavailable";

            var insights = await commAgent.GetInsightsAsync().ConfigureAwait(false);

            if (IsWhatsAppProcess(processName))
            {
                var deep = await _appIntelSettings.GetValueAsync(WinSparkConstants.SettingsWhatsAppDeepContextAccess).ConfigureAwait(false);
                var deepEnabled = string.Equals(deep, "true", StringComparison.OrdinalIgnoreCase);

                var lastTitleEvent = Events
                    .Where(e => IsWhatsAppProcess(e.ProcessName) && e.EventType == EventTypeKind.WindowTitleChanged)
                    .OrderByDescending(e => e.OccurredAtUtc)
                    .FirstOrDefault();
                var lastWhatsAppEvent = Events
                    .Where(e => IsWhatsAppProcess(e.ProcessName))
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

                var unread = Math.Max(insights.UnreadMessageCount, commContext?.UnreadCount ?? 0);
                if (unread == 0 && !string.IsNullOrWhiteSpace(titleSource))
                    unread = CommunicationWindowParser.ExtractUnreadCount(titleSource);
                if (unread == 0 && !string.IsNullOrWhiteSpace(activeTitle))
                    unread = CommunicationWindowParser.ExtractUnreadCount(activeTitle);

                if (deepEnabled && _connectorRegistry.GetConnector(WinSparkConstants.WhatsAppConnectorId) is { } waConnector)
                {
                    try
                    {
                        var state = await waConnector.GetStateAsync().ConfigureAwait(false);
                        if (state.Properties.TryGetValue("UnreadCount", out var unreadText) &&
                            int.TryParse(unreadText, out var connectorUnread))
                            unread = Math.Max(unread, connectorUnread);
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

                contextText = $"Active Chat: {activeChat}";
                if (!deepEnabled)
                    contextText += " [Privacy: message content not read]";

                var lastActivity = lastWhatsAppEvent is not null
                    ? lastWhatsAppEvent.OccurredAtUtc.ToLocalTime().ToString("g")
                    : "—";
                whatsAppOverviewDetail = $"Last Activity: {lastActivity} | Unread: {unread}";
                insightsText = $"Unread: {unread}; Priority: {insights.PriorityScore:P0}";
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

        var recs = new List<AgentRecommendationItemViewModel>();
        if (appAgent is not null)
        {
            foreach (var r in await appAgent.GetAgentRecommendationsAsync().ConfigureAwait(false))
            {
                recs.Add(new AgentRecommendationItemViewModel
                {
                    Id = r.Id, AgentId = r.AgentId, Category = r.Category,
                    Title = r.Title, Description = r.Description, Confidence = r.Confidence
                });
            }
        }
        if (commAgent is not null)
        {
            foreach (var r in await commAgent.GetCommunicationRecommendationsAsync().ConfigureAwait(false))
            {
                recs.Add(new AgentRecommendationItemViewModel
                {
                    Id = r.RecommendationId, AgentId = r.AgentId, Category = r.Category,
                    Title = r.Title, Description = r.Description, Confidence = r.Confidence
                });
            }
        }

        var drafts = new List<DraftAutomationItemViewModel>();
        if (appAgent is not null)
        {
            foreach (var d in await appAgent.GetSuggestedAutomationsAsync().ConfigureAwait(false))
            {
                drafts.Add(new DraftAutomationItemViewModel
                {
                    Name = d.Name, Description = d.Description,
                    Preview = JsonSerializer.Serialize(d, new JsonSerializerOptions { WriteIndented = true })
                });
            }
        }
        if (commAgent is not null)
        {
            foreach (var d in await commAgent.GetSuggestedAutomationsAsync().ConfigureAwait(false))
            {
                drafts.Add(new DraftAutomationItemViewModel
                {
                    Name = d.Name, Description = d.Description,
                    Preview = JsonSerializer.Serialize(d, new JsonSerializerOptions { WriteIndented = true })
                });
            }
        }

        var events = Events
            .Where(e => EventMatchesApp(e, processName))
            .Take(25)
            .ToList();

        IReadOnlyList<AutomationRuleDefinition> allRules = [];
        try
        {
            allRules = await _ruleEngine.GetRulesAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Automation rules could not be loaded for {Process}", processName);
        }

        var matchingRules = allRules
            .Where(r => r.Trigger.Parameters.TryGetValue("processName", out var pn) &&
                        pn.Equals(NormalizeProcessBase(processName), StringComparison.OrdinalIgnoreCase))
            .ToList();

        var audits = await _auditTrailRepository.GetRecentAsync(50).ConfigureAwait(false);
        var matchingAudits = audits
            .Where(a => a.TargetProcessName.Equals(processName, StringComparison.OrdinalIgnoreCase) ||
                        a.TargetProcessName.Equals(NormalizeProcessBase(processName), StringComparison.OrdinalIgnoreCase))
            .Take(15)
            .ToList();

        IReadOnlyList<DetectedWorkflow> matchingWorkflows = [];
        try
        {
            var workflows = await _appIntelWorkflowEngine.GetRecentWorkflowsAsync(20).ConfigureAwait(false);
            matchingWorkflows = workflows
                .Where(w => w.Steps.Any(s => s.Contains(NormalizeProcessBase(processName), StringComparison.OrdinalIgnoreCase)))
                .ToList();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Workflow history could not be loaded for {Process}", processName);
        }

        var earliestStart = SelectedApplication.Windows
            .Where(w => w.StartTimeUtc.HasValue)
            .Select(w => w.StartTimeUtc!.Value)
            .DefaultIfEmpty()
            .Min();

        if (earliestStart == default)
            earliestStart = TryGetProcessStartTimeUtc(SelectedApplication.Windows.FirstOrDefault()?.ProcessId) ?? default;

        var runningTime = earliestStart != default
            ? FormatRunningTime(DateTime.UtcNow - earliestStart)
            : IsWhatsAppProcess(processName)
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

            SelectedAppEvents.Clear();
            foreach (var e in events) SelectedAppEvents.Add(e);

            SelectedAppRecommendations.Clear();
            foreach (var r in recs) SelectedAppRecommendations.Add(r);

            SelectedAppSuggestedAutomations.Clear();
            foreach (var d in drafts) SelectedAppSuggestedAutomations.Add(d);

            SelectedAppApprovedRules.Clear();
            foreach (var rule in matchingRules)
            {
                var vm = new RuleItemViewModel();
                vm.UpdateFrom(rule, _triggerNameMap, _conditionNameMap, _actionNameMap);
                SelectedAppApprovedRules.Add(vm);
            }

            SelectedAppExecutionHistory.Clear();
            foreach (var a in matchingAudits)
                SelectedAppExecutionHistory.Add(new AuditItemViewModel(a));

            SelectedAppWorkflows.Clear();
            foreach (var w in matchingWorkflows)
            {
                SelectedAppWorkflows.Add(new WorkflowItemViewModel
                {
                    WorkflowId = w.WorkflowId, Name = w.Name,
                    Steps = string.Join(" → ", w.Steps),
                    OccurrenceCount = w.OccurrenceCount, Confidence = w.Confidence
                });
            }
        });
    }

    private void ClearSelectedAppCollections()
    {
        SelectedAppEvents.Clear();
        SelectedAppRecommendations.Clear();
        SelectedAppSuggestedAutomations.Clear();
        SelectedAppApprovedRules.Clear();
        SelectedAppExecutionHistory.Clear();
        SelectedAppWorkflows.Clear();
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

        if (string.IsNullOrWhiteSpace(detail) && IsWhatsAppProcess(processName))
        {
            var lastTitleEvent = Events
                .Where(e => IsWhatsAppProcess(e.ProcessName) && e.EventType == EventTypeKind.WindowTitleChanged)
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

        if (IsWhatsAppProcess(processName))
        {
            var titleChanges = Events.Count(e =>
                IsWhatsAppProcess(e.ProcessName) && e.EventType == EventTypeKind.WindowTitleChanged);
            if (titleChanges > 0)
                parts.Add($"Chat switches: {titleChanges}");
        }

        return string.Join("; ", parts);
    }

    private static bool EventMatchesApp(EventItemViewModel e, string processName)
    {
        if (e.ProcessName.Equals(processName, StringComparison.OrdinalIgnoreCase))
            return true;

        if (IsWhatsAppProcess(processName))
            return IsWhatsAppProcess(e.ProcessName);

        var baseName = NormalizeProcessBase(processName);
        return e.ProcessName.Contains(baseName, StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsWhatsAppProcess(string? processName) =>
        !string.IsNullOrWhiteSpace(processName) &&
        processName.Contains("whatsapp", StringComparison.OrdinalIgnoreCase);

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
