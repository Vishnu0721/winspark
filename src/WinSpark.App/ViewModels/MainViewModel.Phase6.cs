using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinSpark.Domain.Entities;
using WinSpark.Domain.Interfaces.AI;
using WinSpark.Domain.Interfaces.Automation;
using WinSpark.Domain.Interfaces.Connectors;
using WinSpark.Domain.Interfaces.Services;
using WinSpark.Domain.Models.AI;

namespace WinSpark.App.ViewModels;

public partial class MainViewModel
{
    private IConnectorHealthService _connectorHealthService = null!;
    private IActionPlanningService _actionPlanningService = null!;
    private IAutomationExecutionService _automationExecutionService = null!;
    private IAutomationTimelineService _timelineService = null!;
    private IAutomationFeedbackService _feedbackService = null!;
    private IApplicationConnectorRegistry _connectorRegistry = null!;

    [ObservableProperty] private string _connectorStatusMessage = "Connectors not loaded.";
    [ObservableProperty] private string _actionPlanPreview = string.Empty;
    [ObservableProperty] private string _actionPlanStatus = string.Empty;
    [ObservableProperty] private string _timelineStatus = string.Empty;

    public ObservableCollection<ConnectorStatusViewModel> ConnectorStatuses { get; } = [];
    public ObservableCollection<AutomationExecutionViewModel> AutomationExecutions { get; } = [];
    public ObservableCollection<AutomationTimelineItemViewModel> AutomationTimeline { get; } = [];

    private void InitializePhase6(
        IAutomationExecutionService automationExecutionService,
        IAutomationTimelineService timelineService,
        IAutomationFeedbackService feedbackService,
        IConnectorHealthService connectorHealthService,
        IActionPlanningService actionPlanningService,
        IApplicationConnectorRegistry connectorRegistry)
    {
        _automationExecutionService = automationExecutionService;
        _timelineService = timelineService;
        _feedbackService = feedbackService;
        _connectorHealthService = connectorHealthService;
        _actionPlanningService = actionPlanningService;
        _connectorRegistry = connectorRegistry;
    }

    private async Task InitializePhase6Async()
    {
        await RefreshConnectorStatusesAsync().ConfigureAwait(false);
        await RefreshAutomationExecutionsAsync().ConfigureAwait(false);
        await RefreshAutomationTimelineAsync().ConfigureAwait(false);
    }

    [RelayCommand]
    private Task RefreshConnectorStatusesAsync() =>
        RunSafeAsync(RefreshConnectorStatusesCoreAsync, msg => ConnectorStatusMessage = msg, "Connector refresh");

    private async Task RefreshConnectorStatusesCoreAsync()
    {
        await _discoveryEngine.DiscoverAsync().ConfigureAwait(false);
        await _connectorHealthService.RefreshAsync().ConfigureAwait(false);
        var statuses = await _connectorHealthService.GetConnectorStatusesAsync().ConfigureAwait(false);

        await _dispatcher.InvokeAsync(() =>
        {
            ConnectorStatuses.Clear();
            foreach (var status in statuses)
                ConnectorStatuses.Add(new ConnectorStatusViewModel(status));

            ConnectorStatusMessage = statuses.Count == 0
                ? "No connectors registered."
                : $"{statuses.Count} connector(s) — {statuses.Count(s => s.IsConnected)} connected.";
        });
    }

    [RelayCommand]
    private Task RefreshAutomationExecutionsAsync() =>
        RunSafeAsync(RefreshAutomationExecutionsCoreAsync, msg => TimelineStatus = msg, "Execution refresh");

    private async Task RefreshAutomationExecutionsCoreAsync()
    {
        var executions = await _automationExecutionService.GetRecentExecutionsAsync(50).ConfigureAwait(false);
        await _dispatcher.InvokeAsync(() =>
        {
            AutomationExecutions.Clear();
            foreach (var execution in executions)
                AutomationExecutions.Add(new AutomationExecutionViewModel(execution));
        });
    }

    [RelayCommand]
    private Task RefreshAutomationTimelineAsync() =>
        RunSafeAsync(RefreshAutomationTimelineCoreAsync, msg => TimelineStatus = msg, "Timeline refresh");

    private async Task RefreshAutomationTimelineCoreAsync()
    {
        var entries = await _timelineService.GetRecentAsync(100).ConfigureAwait(false);
        await _dispatcher.InvokeAsync(() =>
        {
            AutomationTimeline.Clear();
            foreach (var entry in entries.OrderByDescending(e => e.OccurredAtUtc))
                AutomationTimeline.Add(new AutomationTimelineItemViewModel(entry));

            TimelineStatus = $"{entries.Count} lifecycle event(s) recorded.";
        });
    }

    private async Task<string?> TryGetConnectorSummaryAsync(string connectorId, CancellationToken cancellationToken = default)
    {
        var connector = _connectorRegistry.GetConnector(connectorId);
        if (connector is null)
            return null;

        try
        {
            var state = await connector.GetStateAsync(cancellationToken).ConfigureAwait(false);
            return state.IsConnected ? state.Summary : $"{connector.Platform}: not connected";
        }
        catch (Exception ex)
        {
            return $"{connector.Platform}: scan failed ({ex.Message})";
        }
    }

    [RelayCommand]
    private async Task GenerateActionPlanAsync()
    {
        if (string.IsNullOrWhiteSpace(NaturalLanguageInput))
        {
            ActionPlanStatus = "Enter an intent in the AI input field first.";
            return;
        }

        ActionPlanStatus = "Generating action plan...";
        var plan = await _actionPlanningService.CreatePlanAsync(NaturalLanguageInput).ConfigureAwait(false);
        if (plan is null)
        {
            ActionPlanStatus = "Could not generate action plan.";
            return;
        }

        ActionPlanPreview = System.Text.Json.JsonSerializer.Serialize(plan, new System.Text.Json.JsonSerializerOptions { WriteIndented = true });
        ActionPlanStatus = $"Plan generated ({plan.Actions.Count} actions, {plan.VerificationSteps.Count} verification steps, confidence {plan.Confidence:P0}).";

        await _timelineService.RecordAsync(
            AutomationTimelineStage.Analyzed,
            $"Action plan generated for: {NaturalLanguageInput}",
            detailsJson: ActionPlanPreview).ConfigureAwait(false);
        await RefreshAutomationTimelineAsync().ConfigureAwait(false);
    }

    [RelayCommand]
    private async Task RejectDraftRuleAsync()
    {
        var draft = _pendingIntentDraftRule ?? TryParseDraftFromPreview(DraftRulePreview);
        if (draft is null)
        {
            IntentResult = "No draft rule to reject.";
            return;
        }

        await _feedbackService.RecordRuleRejectedAsync(draft.Name, "User rejected draft", CancellationToken.None).ConfigureAwait(false);
        await _timelineService.RecordAsync(AutomationTimelineStage.Approved, $"User rejected draft '{draft.Name}'").ConfigureAwait(false);

        var history = await _intentHistoryRepository.GetRecentAsync(1).ConfigureAwait(false);
        if (history.Count > 0)
            await _intentHistoryRepository.MarkRejectedAsync(history[0].Id).ConfigureAwait(false);

        IntentResult = $"Draft '{draft.Name}' rejected.";
        await RefreshAutomationTimelineAsync().ConfigureAwait(false);
    }
}

public sealed class ConnectorStatusViewModel
{
    public ConnectorStatusViewModel(Domain.Models.Connectors.ConnectorHealthStatus status)
    {
        ConnectorId = status.ConnectorId;
        DisplayName = status.DisplayName;
        IsConnected = status.IsConnected;
        LastScanDisplay = status.LastScanUtc?.ToLocalTime().ToString("g") ?? "—";
        CapabilitiesDisplay = $"Read: {(status.CanRead ? "Yes" : "No")} | Write: {(status.CanWrite ? "Yes" : "No")} | Verify: {(status.CanVerify ? "Yes" : "No")}";
        LastError = status.LastError ?? string.Empty;
        Summary = status.Summary;
        StatusDisplay = status.IsConnected ? "Connected" : "Disconnected";
    }

    public string ConnectorId { get; }
    public string DisplayName { get; }
    public bool IsConnected { get; }
    public string StatusDisplay { get; }
    public string LastScanDisplay { get; }
    public string CapabilitiesDisplay { get; }
    public string LastError { get; }
    public string Summary { get; }
}

public sealed class AutomationExecutionViewModel
{
    public AutomationExecutionViewModel(AutomationExecutionEntity entity)
    {
        ExecutionId = entity.ExecutionId;
        RuleName = entity.RuleName;
        Status = entity.Status;
        VerificationStatus = entity.VerificationStatus;
        StartedDisplay = entity.StartedAtUtc.ToLocalTime().ToString("g");
        CompletedDisplay = entity.CompletedAtUtc?.ToLocalTime().ToString("g") ?? "—";
        Error = entity.Error ?? string.Empty;
        VerificationResult = entity.VerificationResult ?? string.Empty;
        Source = entity.Source;
        VerificationLevel = entity.VerificationLevel;
        VerificationConfidence = entity.VerificationConfidence;
    }

    public string ExecutionId { get; }
    public string RuleName { get; }
    public string Status { get; }
    public string VerificationStatus { get; }
    public string StartedDisplay { get; }
    public string CompletedDisplay { get; }
    public string Error { get; }
    public string VerificationResult { get; }
    public string Source { get; }
    public int VerificationLevel { get; }
    public double VerificationConfidence { get; }
}

public sealed class AutomationTimelineItemViewModel
{
    public AutomationTimelineItemViewModel(AutomationTimelineEntry entry)
    {
        Stage = entry.Stage;
        Summary = entry.Summary;
        TimeDisplay = entry.OccurredAtUtc.ToLocalTime().ToString("g");
        ExecutionId = entry.ExecutionId ?? "—";
        RuleIdDisplay = entry.RuleId?.ToString() ?? "—";
    }

    public string Stage { get; }
    public string Summary { get; }
    public string TimeDisplay { get; }
    public string ExecutionId { get; }
    public string RuleIdDisplay { get; }
}
