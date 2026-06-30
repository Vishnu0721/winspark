using System.Collections.ObjectModel;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinSpark.AI.Agents.Communication;
using WinSpark.Domain.Constants;
using WinSpark.Domain.Interfaces.Agents;
using WinSpark.Domain.Interfaces.AI;
using WinSpark.Domain.Interfaces.Repositories;
using WinSpark.Domain.Models.Communication;

namespace WinSpark.App.ViewModels;

public partial class MainViewModel
{
    private ICommunicationAgentManager _communicationManager = null!;
    private IConversationAnalysisEngine _conversationEngine = null!;
    private IMeetingAnalysisEngine _meetingEngine = null!;
    private IActionItemEngine _actionItemEngine = null!;
    private IConversationSummaryRepository _summaryRepository = null!;
    private IMeetingInsightRepository _meetingRepository = null!;
    private IActionItemRepository _actionItemRepository = null!;
    private IAISafetyService _communicationSafetyService = null!;

    [ObservableProperty] private string _communicationsStatus = "Communications not loaded.";
    [ObservableProperty] private string _activeCommunicationContext = "No active communication context.";
    [ObservableProperty] private string _selectedDraftResponsePreview = string.Empty;

    public ObservableCollection<CommunicationAgentItemViewModel> CommunicationAgents { get; } = [];
    public ObservableCollection<CommunicationMessageItemViewModel> CommunicationMessages { get; } = [];
    public ObservableCollection<MeetingInsightItemViewModel> MeetingInsights { get; } = [];
    public ObservableCollection<ActionItemViewModel> ActionItems { get; } = [];
    public ObservableCollection<ConversationSummaryItemViewModel> ConversationSummaries { get; } = [];
    public ObservableCollection<DraftResponseItemViewModel> DraftResponses { get; } = [];
    public ObservableCollection<CommunicationRecommendationItemViewModel> CommunicationRecommendations { get; } = [];
    public ObservableCollection<DraftAutomationItemViewModel> CommunicationAutomations { get; } = [];

    private void InitializeCommunications(
        ICommunicationAgentManager communicationManager,
        IConversationAnalysisEngine conversationEngine,
        IMeetingAnalysisEngine meetingEngine,
        IActionItemEngine actionItemEngine,
        IConversationSummaryRepository summaryRepository,
        IMeetingInsightRepository meetingRepository,
        IActionItemRepository actionItemRepository,
        IAISafetyService communicationSafetyService)
    {
        _communicationManager = communicationManager;
        _conversationEngine = conversationEngine;
        _meetingEngine = meetingEngine;
        _actionItemEngine = actionItemEngine;
        _summaryRepository = summaryRepository;
        _meetingRepository = meetingRepository;
        _actionItemRepository = actionItemRepository;
        _communicationSafetyService = communicationSafetyService;
    }

    private async Task InitializeCommunicationsAsync()
    {
        await RefreshCommunicationAgentsAsync().ConfigureAwait(false);
        await _dispatcher.InvokeAsync(() => CommunicationsStatus = "Communication agents loaded. All actions require user approval.");
    }

    [RelayCommand]
    private async Task RefreshCommunicationAgentsAsync()
    {
        var agents = _communicationManager.GetAgents();
        await _dispatcher.InvokeAsync(() =>
        {
            CommunicationAgents.Clear();
            foreach (var agent in agents)
            {
                CommunicationAgents.Add(new CommunicationAgentItemViewModel
                {
                    AgentId = agent.AgentId,
                    DisplayName = agent.DisplayName,
                    Version = agent.Version,
                    Platform = GetPlatform(agent),
                    Description = agent.Description,
                    IsEnabled = agent.IsEnabled,
                    SupportedProcesses = string.Join(", ", agent.SupportedProcessNames)
                });
            }
        });
    }

    private static string GetPlatform(ICommunicationAgent agent) =>
        agent switch
        {
            _ when agent.AgentId == "outlook-agent" => "Outlook",
            _ when agent.AgentId == "teams-agent" => "Teams",
            _ when agent.AgentId == "whatsapp-agent" => "WhatsApp",
            _ when agent.AgentId == "slack-agent" => "Slack",
            _ => "Unknown"
        };

    [RelayCommand]
    private Task RefreshAllCommunicationsDataAsync() =>
        RunSafeAsync(RefreshAllCommunicationsDataCoreAsync, msg => CommunicationsStatus = msg, "Communication refresh");

    private async Task RefreshAllCommunicationsDataCoreAsync()
    {
        await EnsureFreshSnapshotAsync().ConfigureAwait(false);

        await RunCommunicationStepAsync("agents", RefreshCommunicationAgentsAsync).ConfigureAwait(false);
        await RunCommunicationStepAsync("messages", RefreshCommunicationMessagesAsync).ConfigureAwait(false);
        await RunCommunicationStepAsync("meetings", RefreshMeetingInsightsAsync).ConfigureAwait(false);
        await RunCommunicationStepAsync("action items", RefreshActionItemsAsync).ConfigureAwait(false);
        await RunCommunicationStepAsync("summaries", RefreshConversationSummariesAsync).ConfigureAwait(false);
        await RunCommunicationStepAsync("draft responses", RefreshDraftResponsesAsync).ConfigureAwait(false);
        await RunCommunicationStepAsync("recommendations", RefreshCommunicationRecommendationsAsync).ConfigureAwait(false);
        await RunCommunicationStepAsync("automations", RefreshCommunicationAutomationsAsync).ConfigureAwait(false);
        await RunCommunicationStepAsync("active context", ExtractActiveCommunicationContextCoreAsync).ConfigureAwait(false);

        await _timelineService.RecordAsync(
            Domain.Entities.AutomationTimelineStage.Detected,
            "Communication data refreshed").ConfigureAwait(false);
        await _dispatcher.InvokeAsync(() => CommunicationsStatus = $"Refreshed at {DateTime.Now:HH:mm:ss} — snapshot is current.");
    }

    private async Task EnsureFreshSnapshotAsync()
    {
        await _discoveryEngine.DiscoverAsync().ConfigureAwait(false);
    }

    private async Task RunCommunicationStepAsync(string stepName, Func<Task> step)
    {
        try
        {
            await step().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Communication refresh step '{Step}' failed", stepName);
            await _dispatcher.InvokeAsync(() =>
                CommunicationsStatus = $"Partial refresh — '{stepName}' failed: {ex.Message}");
        }
    }

    [RelayCommand]
    private Task ExtractActiveCommunicationContextAsync() =>
        RunSafeAsync(ExtractActiveCommunicationContextCoreAsync, msg => ActiveCommunicationContext = msg, "Context extraction");

    private async Task ExtractActiveCommunicationContextCoreAsync()
    {
        await EnsureFreshSnapshotAsync().ConfigureAwait(false);
        var (context, selectionNote) = await ResolveCommunicationContextAsync().ConfigureAwait(false);
        string summary;

        if (context is not null)
        {
            summary = context.Summary;
            if (context.Platform.Equals("WhatsApp", StringComparison.OrdinalIgnoreCase))
            {
                var connectorSummary = await TryGetConnectorSummaryAsync(WinSparkConstants.WhatsAppConnectorId).ConfigureAwait(false);
                if (!string.IsNullOrWhiteSpace(connectorSummary))
                    summary += $"\n[Connector] {connectorSummary}";
            }
        }
        else
        {
            summary = selectionNote ?? "No communication agent matched a visible window.";
        }

        await _dispatcher.InvokeAsync(() =>
        {
            ActiveCommunicationContext = summary;
            CommunicationsStatus = $"Context extracted at {DateTime.Now:HH:mm:ss}.";
        });
    }

    private async Task<(ConversationContext? Context, string? SelectionNote)> ResolveCommunicationContextAsync()
    {
        if (SelectedAppIsWhatsApp)
        {
            var whatsAppAgent = _communicationManager.GetAgents()
                .FirstOrDefault(a => a.AgentId == WhatsAppAgent.Id && a.IsEnabled);
            if (whatsAppAgent is not null)
            {
                var whatsAppContext = await whatsAppAgent.ExtractConversationContextAsync().ConfigureAwait(false);
                if (whatsAppContext is not null)
                    return (whatsAppContext, null);
            }
        }

        if (SelectedApplication is not null && !IsWinSparkProcess(SelectedApplication.ProcessName))
        {
            var selectedAgent = _communicationManager.GetAgentForProcess(SelectedApplication.ProcessName);
            if (selectedAgent is null)
            {
                return (null,
                    $"Selected: {SelectedApplication.FriendlyName} — not a communication app. " +
                    "Select WhatsApp, Outlook, Teams, or Slack in the sidebar, or use Overview for browser/app details.");
            }

            var selectedContext = await _communicationManager
                .ExtractContextForProcessAsync(SelectedApplication.ProcessName)
                .ConfigureAwait(false);
            if (selectedContext is not null)
                return (selectedContext, null);
        }

        var active = _discoveryEngine.CurrentSnapshot?.Windows.FirstOrDefault(w => w.IsActive);
        if (active is not null && !IsWinSparkProcess(active.ProcessName))
        {
            var activeContext = await _communicationManager.ExtractContextForProcessAsync(active.ProcessName).ConfigureAwait(false);
            if (activeContext is not null)
                return (activeContext, null);

            if (_communicationManager.GetAgentForProcess(active.ProcessName) is null)
            {
                return (null,
                    $"Active window ({active.Title}) is not a supported communication app. " +
                    "Select WhatsApp, Outlook, Teams, or Slack in the sidebar.");
            }
        }

        var commProcesses = new[] { "WhatsApp", "OUTLOOK", "Teams", "Slack" };
        var snapshot = _discoveryEngine.CurrentSnapshot;
        if (snapshot is not null)
        {
            foreach (var process in commProcesses)
            {
                var window = snapshot.Windows.FirstOrDefault(w =>
                {
                    if (process.Equals("WhatsApp", StringComparison.OrdinalIgnoreCase))
                        return IsWhatsAppObservationTarget(w.ProcessName, w.Title);

                    return w.ProcessName.Contains(process, StringComparison.OrdinalIgnoreCase);
                });
                if (window is null)
                    continue;

                var resolved = await _communicationManager.ExtractContextForProcessAsync(window.ProcessName).ConfigureAwait(false);
                if (resolved is not null)
                    return (resolved, null);
            }
        }

        return (null, "No communication apps are running.");
    }

    private static bool IsWinSparkProcess(string processName) =>
        processName.Contains("winSpark", StringComparison.OrdinalIgnoreCase) ||
        processName.Contains("WinSpark", StringComparison.OrdinalIgnoreCase);

    [RelayCommand]
    private async Task RefreshCommunicationMessagesAsync()
    {
        var messages = await _communicationManager.GetAllMessagesAsync().ConfigureAwait(false);
        await _dispatcher.InvokeAsync(() =>
        {
            CommunicationMessages.Clear();
            foreach (var m in messages)
            {
                CommunicationMessages.Add(new CommunicationMessageItemViewModel
                {
                    Sender = m.Sender,
                    Subject = m.Subject,
                    Preview = m.Preview,
                    Channel = m.Channel,
                    IsUnread = m.IsUnread,
                    IsMention = m.IsMention,
                    IsHighPriority = m.IsHighPriority
                });
            }
        });
    }

    [RelayCommand]
    private async Task RefreshMeetingInsightsAsync()
    {
        var contexts = await _communicationManager.ExtractAllContextsAsync().ConfigureAwait(false);
        var messages = await _communicationManager.GetAllMessagesAsync().ConfigureAwait(false);
        await _meetingEngine.AnalyzeMeetingsAsync(contexts, messages).ConfigureAwait(false);

        var stored = await _meetingRepository.GetRecentAsync(30).ConfigureAwait(false);
        await _dispatcher.InvokeAsync(() =>
        {
            MeetingInsights.Clear();
            foreach (var m in stored)
            {
                MeetingInsights.Add(new MeetingInsightItemViewModel
                {
                    Title = m.Title,
                    Platform = m.Platform,
                    InsightType = m.InsightType,
                    Status = m.Status,
                    Description = m.Description,
                    Confidence = m.Confidence
                });
            }
        });
    }

    [RelayCommand]
    private async Task RefreshActionItemsAsync()
    {
        var contexts = await _communicationManager.ExtractAllContextsAsync().ConfigureAwait(false);
        var messages = await _communicationManager.GetAllMessagesAsync().ConfigureAwait(false);
        await _actionItemEngine.ExtractActionItemsAsync(contexts, messages).ConfigureAwait(false);

        var stored = await _actionItemRepository.GetPendingAsync(30).ConfigureAwait(false);
        await _dispatcher.InvokeAsync(() =>
        {
            ActionItems.Clear();
            foreach (var a in stored)
            {
                ActionItems.Add(new ActionItemViewModel
                {
                    Title = a.Title,
                    Description = a.Description,
                    ActionType = a.ActionType,
                    SourceConversation = a.SourceConversation,
                    AgentId = a.AgentId,
                    Deadline = a.DeadlineUtc?.ToLocalTime().ToString("g") ?? "—",
                    RequiresApproval = a.RequiresApproval
                });
            }
        });
    }

    [RelayCommand]
    private async Task RefreshConversationSummariesAsync()
    {
        var contexts = await _communicationManager.ExtractAllContextsAsync().ConfigureAwait(false);
        var messages = await _communicationManager.GetAllMessagesAsync().ConfigureAwait(false);
        await _conversationEngine.AnalyzeAllAsync(contexts, messages).ConfigureAwait(false);

        var stored = await _summaryRepository.GetRecentAsync(30).ConfigureAwait(false);
        await _dispatcher.InvokeAsync(() =>
        {
            ConversationSummaries.Clear();
            foreach (var s in stored)
            {
                ConversationSummaries.Add(new ConversationSummaryItemViewModel
                {
                    ConversationTitle = s.ConversationTitle,
                    Platform = s.Platform,
                    Summary = s.Summary,
                    PriorityScore = s.PriorityScore,
                    AgentId = s.AgentId
                });
            }
        });
    }

    [RelayCommand]
    private async Task RefreshDraftResponsesAsync()
    {
        var drafts = await _communicationManager.GetAllDraftResponsesAsync().ConfigureAwait(false);
        await _dispatcher.InvokeAsync(() =>
        {
            DraftResponses.Clear();
            foreach (var d in drafts)
            {
                DraftResponses.Add(new DraftResponseItemViewModel
                {
                    AgentId = d.AgentId,
                    ConversationTitle = d.ConversationTitle,
                    Subject = d.Subject,
                    Body = d.Body,
                    Tone = d.Tone,
                    Preview = $"{d.Subject}\n{d.Body}"
                });
            }
        });
    }

    [RelayCommand]
    private async Task RefreshCommunicationRecommendationsAsync()
    {
        var recs = await _communicationManager.GetAllRecommendationsAsync().ConfigureAwait(false);
        await _dispatcher.InvokeAsync(() =>
        {
            CommunicationRecommendations.Clear();
            foreach (var r in recs)
            {
                CommunicationRecommendations.Add(new CommunicationRecommendationItemViewModel
                {
                    AgentId = r.AgentId,
                    Category = r.Category,
                    Title = r.Title,
                    Description = r.Description,
                    Confidence = r.Confidence
                });
            }
        });
    }

    [RelayCommand]
    private async Task RefreshCommunicationAutomationsAsync()
    {
        var agentDrafts = await _communicationManager.GetAllSuggestedAutomationsAsync().ConfigureAwait(false);
        var contexts = await _communicationManager.ExtractAllContextsAsync().ConfigureAwait(false);
        var messages = await _communicationManager.GetAllMessagesAsync().ConfigureAwait(false);
        var actionItems = await _actionItemEngine.ExtractActionItemsAsync(contexts, messages).ConfigureAwait(false);
        var actionDrafts = await _actionItemEngine.CreateDraftAutomationsAsync(actionItems).ConfigureAwait(false);

        var all = agentDrafts.Concat(actionDrafts).ToList();
        await _dispatcher.InvokeAsync(() =>
        {
            CommunicationAutomations.Clear();
            foreach (var d in all)
            {
                CommunicationAutomations.Add(new DraftAutomationItemViewModel
                {
                    Name = d.Name,
                    Description = d.Description,
                    Preview = JsonSerializer.Serialize(d, new JsonSerializerOptions { WriteIndented = true })
                });
            }
        });
    }

    [RelayCommand]
    private async Task ViewDraftResponseAsync(DraftResponseItemViewModel? draft)
    {
        if (draft is null) return;
        await _dispatcher.InvokeAsync(() => SelectedDraftResponsePreview = draft.Preview);
    }

    [RelayCommand]
    private async Task ApproveCommunicationAutomationAsync(DraftAutomationItemViewModel? draft)
    {
        if (draft is null) return;

        var parsed = TryParseDraftFromPreview(draft.Preview);
        if (parsed is null)
        {
            await _dispatcher.InvokeAsync(() => CommunicationsStatus = $"Failed to parse draft '{draft.Name}'.");
            return;
        }

        var result = await ApproveAndExecuteDraftAsync(parsed, "communication.automation.approved", "Communication", _communicationSafetyService).ConfigureAwait(false);
        await _dispatcher.InvokeAsync(() => CommunicationsStatus = result.Success
            ? $"Draft '{draft.Name}' approved. Rule {result.RuleId} created, enabled, executed, and verified."
            : $"Draft '{draft.Name}' approved but execution failed: {result.ExecutionMessage}");
    }

    [RelayCommand]
    private async Task ApproveDraftResponseAsync(DraftResponseItemViewModel? draft)
    {
        if (draft is null) return;
        await _communicationSafetyService.LogAuditAsync("communication.response.approved",
            $"User approved draft response for {draft.ConversationTitle} — not sent automatically").ConfigureAwait(false);
        await _dispatcher.InvokeAsync(() => CommunicationsStatus = $"Draft response for '{draft.ConversationTitle}' approved. User must send manually.");
    }
}

public sealed class CommunicationAgentItemViewModel
{
    public string AgentId { get; init; } = string.Empty;
    public string DisplayName { get; init; } = string.Empty;
    public string Version { get; init; } = string.Empty;
    public string Platform { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public bool IsEnabled { get; init; }
    public string SupportedProcesses { get; init; } = string.Empty;
}

public sealed class CommunicationMessageItemViewModel
{
    public string Sender { get; init; } = string.Empty;
    public string Subject { get; init; } = string.Empty;
    public string Preview { get; init; } = string.Empty;
    public string Channel { get; init; } = string.Empty;
    public bool IsUnread { get; init; }
    public bool IsMention { get; init; }
    public bool IsHighPriority { get; init; }
}

public sealed class MeetingInsightItemViewModel
{
    public string Title { get; init; } = string.Empty;
    public string Platform { get; init; } = string.Empty;
    public string InsightType { get; init; } = string.Empty;
    public string Status { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public double Confidence { get; init; }
}

public sealed class ActionItemViewModel
{
    public string Title { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public string ActionType { get; init; } = string.Empty;
    public string SourceConversation { get; init; } = string.Empty;
    public string AgentId { get; init; } = string.Empty;
    public string Deadline { get; init; } = string.Empty;
    public bool RequiresApproval { get; init; }
}

public sealed class ConversationSummaryItemViewModel
{
    public string ConversationTitle { get; init; } = string.Empty;
    public string Platform { get; init; } = string.Empty;
    public string Summary { get; init; } = string.Empty;
    public double PriorityScore { get; init; }
    public string AgentId { get; init; } = string.Empty;
}

public sealed class DraftResponseItemViewModel
{
    public string AgentId { get; init; } = string.Empty;
    public string ConversationTitle { get; init; } = string.Empty;
    public string Subject { get; init; } = string.Empty;
    public string Body { get; init; } = string.Empty;
    public string Tone { get; init; } = string.Empty;
    public string Preview { get; init; } = string.Empty;
}

public sealed class CommunicationRecommendationItemViewModel
{
    public string AgentId { get; init; } = string.Empty;
    public string Category { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public double Confidence { get; init; }
}
