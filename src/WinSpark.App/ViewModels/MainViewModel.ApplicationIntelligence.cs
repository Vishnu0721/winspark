using System.Collections.ObjectModel;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinSpark.AI.Agents.Communication;
using WinSpark.Domain.Constants;
using WinSpark.Domain.Interfaces.Agents;
using WinSpark.Domain.Interfaces.Repositories;
using WinSpark.Domain.Models.Agents;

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
    [ObservableProperty] private string _selectedAppDomain = "Information currently unavailable";
    [ObservableProperty] private string _selectedAppUrl = "URL unavailable";
    [ObservableProperty] private string _selectedAppAgentName = "—";
    [ObservableProperty] private bool _selectedAppHasAgent;
    [ObservableProperty] private bool _selectedAppIsCommunication;
    [ObservableProperty] private bool _whatsappDeepContextEnabled;
    [ObservableProperty] private string _whatsappPrivacyNotice = "WhatsApp message content is not read by default. Enable Deep Context Access only if you accept privacy implications.";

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
        await _dispatcher.InvokeAsync(() => WhatsappDeepContextEnabled = string.Equals(deep, "true", StringComparison.OrdinalIgnoreCase));
    }

    [RelayCommand]
    private async Task SaveWhatsAppPrivacySettingsAsync()
    {
        await _appIntelSettings.SetValueAsync(WinSparkConstants.SettingsWhatsAppDeepContextAccess,
            WhatsappDeepContextEnabled ? "true" : "false").ConfigureAwait(false);

        WhatsappPrivacyNotice = WhatsappDeepContextEnabled
            ? "Deep Context Access enabled. UI automation may read control values. Message sending remains disabled."
            : "WhatsApp message content is not read. Only window metadata and unread indicators are used.";

        if (SelectedApplication is not null)
            await RefreshApplicationIntelligenceAsync().ConfigureAwait(false);
    }

    [RelayCommand]
    private async Task RefreshApplicationIntelligenceAsync()
    {
        if (SelectedApplication is null)
        {
            await _dispatcher.InvokeAsync(() =>
            {
                SelectedAppStatus = "—";
                SelectedAppRunningTime = "Information currently unavailable";
                SelectedAppContext = "Select an application from the left panel.";
                SelectedAppInsights = "Information currently unavailable";
                SelectedAppDomain = "Information currently unavailable";
                SelectedAppUrl = "URL unavailable";
                SelectedAppAgentName = "—";
                SelectedAppHasAgent = false;
                SelectedAppIsCommunication = false;
                ClearSelectedAppCollections();
            });
            return;
        }

        var processName = SelectedApplication.ProcessName;
        var appAgent = _appIntelAgentManager.GetAgentForProcess(processName);
        var commAgent = _appIntelCommManager.GetAgentForProcess(processName);

        string contextText;
        string insightsText;
        string domain = "Information currently unavailable";
        string url = "URL unavailable";

        if (commAgent is not null)
        {
            var commContext = await _appIntelCommManager.ExtractContextForProcessAsync(processName).ConfigureAwait(false);
            contextText = commContext?.Summary ?? "Information currently unavailable";

            if (commAgent.AgentId == WhatsAppAgent.Id)
            {
                var deep = await _appIntelSettings.GetValueAsync(WinSparkConstants.SettingsWhatsAppDeepContextAccess).ConfigureAwait(false);
                var deepEnabled = string.Equals(deep, "true", StringComparison.OrdinalIgnoreCase);
                if (!deepEnabled)
                    contextText += " [Privacy: message content not read]";
            }

            var insights = await commAgent.GetInsightsAsync().ConfigureAwait(false);
            insightsText = insights.Highlights.Count > 0
                ? string.Join("; ", insights.Highlights)
                : $"Unread: {insights.UnreadMessageCount}, Priority: {insights.PriorityScore:P0}";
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
            .Where(e => e.ProcessName.Equals(processName, StringComparison.OrdinalIgnoreCase))
            .Take(25)
            .ToList();

        var allRules = await _ruleEngine.GetRulesAsync().ConfigureAwait(false);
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

        var workflows = await _appIntelWorkflowEngine.GetRecentWorkflowsAsync(20).ConfigureAwait(false);
        var matchingWorkflows = workflows
            .Where(w => w.Steps.Any(s => s.Contains(NormalizeProcessBase(processName), StringComparison.OrdinalIgnoreCase)))
            .ToList();

        var earliestStart = SelectedApplication.Windows
            .Where(w => w.StartTimeUtc.HasValue)
            .Select(w => w.StartTimeUtc!.Value)
            .DefaultIfEmpty()
            .Min();

        var runningTime = earliestStart != default
            ? FormatRunningTime(DateTime.UtcNow - earliestStart)
            : "Information currently unavailable";

        var status = SelectedApplication.HasActiveWindow ? "Active" : "Running";

        await _dispatcher.InvokeAsync(() =>
        {
            SelectedAppStatus = status;
            SelectedAppRunningTime = runningTime;
            SelectedAppContext = contextText;
            SelectedAppInsights = insightsText;
            SelectedAppDomain = domain;
            SelectedAppUrl = url;
            SelectedAppAgentName = appAgent?.DisplayName ?? commAgent?.DisplayName ?? "None";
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
}
