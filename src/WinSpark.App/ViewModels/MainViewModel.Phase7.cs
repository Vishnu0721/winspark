using System.Collections.ObjectModel;
using System.Text.Json;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinSpark.Domain.Constants;
using WinSpark.Domain.Interfaces.Connectors;
using WinSpark.Domain.Interfaces.Services;
using WinSpark.Domain.Models.Connectors;

namespace WinSpark.App.ViewModels;

public partial class MainViewModel
{
    private IConnectorDiagnosticsService _connectorDiagnostics = null!;
    private IUiSelectorEngine _selectorEngine = null!;
    private IConnectorValidationService _connectorValidation = null!;
    private IReliabilityMetricsService _reliabilityMetrics = null!;
    private IAutomationReplayService _automationReplay = null!;

    [ObservableProperty] private string _diagnosticsStatus = "Select a connector and refresh the UI tree.";
    [ObservableProperty] private string _diagnosticsTreeJson = string.Empty;
    [ObservableProperty] private string _selectedDiagnosticNodeJson = string.Empty;
    [ObservableProperty] private string _validationDashboardStatus = string.Empty;
    [ObservableProperty] private string _reliabilityHealthSummary = string.Empty;
    [ObservableProperty] private string _selectorStatus = string.Empty;
    [ObservableProperty] private string _replayDetail = string.Empty;
    [ObservableProperty] private string _selectedConnectorId = WinSparkConstants.WhatsAppConnectorId;
    [ObservableProperty] private AutomationExecutionViewModel? _selectedExecution;

    public ObservableCollection<ConnectorValidationSummaryViewModel> ValidationSummaries { get; } = [];
    public ObservableCollection<ConnectorDiagnosticNodeViewModel> DiagnosticNodes { get; } = [];
    public ObservableCollection<UiSelectorViewModel> SavedSelectors { get; } = [];

    private void InitializePhase7(
        IConnectorDiagnosticsService connectorDiagnostics,
        IUiSelectorEngine selectorEngine,
        IConnectorValidationService connectorValidation,
        IReliabilityMetricsService reliabilityMetrics,
        IAutomationReplayService automationReplay)
    {
        _connectorDiagnostics = connectorDiagnostics;
        _selectorEngine = selectorEngine;
        _connectorValidation = connectorValidation;
        _reliabilityMetrics = reliabilityMetrics;
        _automationReplay = automationReplay;
    }

    private async Task InitializePhase7Async()
    {
        await RefreshValidationDashboardAsync().ConfigureAwait(false);
        await RefreshReliabilityHealthAsync().ConfigureAwait(false);
    }

    [RelayCommand]
    private Task RefreshValidationDashboardAsync() =>
        RunSafeAsync(RefreshValidationDashboardCoreAsync, msg => ValidationDashboardStatus = msg, "Validation dashboard");

    private async Task RefreshValidationDashboardCoreAsync()
    {
        var summaries = await _connectorValidation.GetValidationSummariesAsync().ConfigureAwait(false);
        await _dispatcher.InvokeAsync(() =>
        {
            ValidationSummaries.Clear();
            foreach (var s in summaries)
                ValidationSummaries.Add(new ConnectorValidationSummaryViewModel(s));
            ValidationDashboardStatus = summaries.Count == 0
                ? "No validation runs yet. Run WhatsApp harness to collect metrics."
                : $"{summaries.Count} connector(s) tracked.";
        });
    }

    [RelayCommand]
    private Task RefreshReliabilityHealthAsync() =>
        RunSafeAsync(async () =>
        {
            var report = await _reliabilityMetrics.GetHealthReportAsync().ConfigureAwait(false);
            await _dispatcher.InvokeAsync(() =>
                ReliabilityHealthSummary = $"Overall: {report.OverallReliability:P0} | {report.Summary}");
        }, _ => { }, "Reliability health");

    [RelayCommand]
    private Task RefreshConnectorDiagnosticsAsync() =>
        RunSafeAsync(RefreshConnectorDiagnosticsCoreAsync, msg => DiagnosticsStatus = msg, "Connector diagnostics");

    private async Task RefreshConnectorDiagnosticsCoreAsync()
    {
        await _discoveryEngine.DiscoverAsync().ConfigureAwait(false);
        var tree = await _connectorDiagnostics.CaptureTreeAsync(SelectedConnectorId).ConfigureAwait(false);
        if (tree is null)
        {
            await _dispatcher.InvokeAsync(() =>
            {
                DiagnosticNodes.Clear();
                DiagnosticsTreeJson = string.Empty;
                DiagnosticsStatus = "No window found for selected connector.";
            });
            return;
        }

        var flat = FlattenDiagnosticNodes(tree).ToList();
        var json = JsonSerializer.Serialize(tree, new JsonSerializerOptions { WriteIndented = true });
        await _dispatcher.InvokeAsync(() =>
        {
            DiagnosticNodes.Clear();
            foreach (var node in flat)
                DiagnosticNodes.Add(node);
            DiagnosticsTreeJson = json;
            DiagnosticsStatus = $"Captured {flat.Count} node(s) at {DateTime.Now:HH:mm:ss}";
        });
    }

    [RelayCommand]
    private async Task CopyDiagnosticSelectorAsync(ConnectorDiagnosticNodeViewModel? node)
    {
        if (node is null) return;
        await _dispatcher.InvokeAsync(() =>
        {
            SelectedDiagnosticNodeJson = node.SelectorJson;
            Clipboard.SetText(node.SelectorJson);
            DiagnosticsStatus = "Selector copied to clipboard.";
        });
    }

    [RelayCommand]
    private async Task ExportDiagnosticTreeAsync()
    {
        await _dispatcher.InvokeAsync(() =>
        {
            if (!string.IsNullOrWhiteSpace(DiagnosticsTreeJson))
                Clipboard.SetText(DiagnosticsTreeJson);
            DiagnosticsStatus = "Diagnostic tree JSON copied to clipboard.";
        });
    }

    [RelayCommand]
    private Task HighlightDiagnosticNodeAsync(ConnectorDiagnosticNodeViewModel? node) =>
        RunSafeAsync(async () =>
        {
            if (node is null) return;
            var selector = JsonSerializer.Deserialize<UiControlSelector>(node.SelectorJson) ?? new UiControlSelector();
            var ok = await _connectorDiagnostics.HighlightControlAsync(SelectedConnectorId, selector).ConfigureAwait(false);
            await _dispatcher.InvokeAsync(() =>
                DiagnosticsStatus = ok ? "Focused selected control." : "Could not focus control.");
        }, msg => DiagnosticsStatus = msg, "Highlight control");

    [RelayCommand]
    private Task SaveDiagnosticSelectorAsync(ConnectorDiagnosticNodeViewModel? node) =>
        RunSafeAsync(async () =>
        {
            if (node is null) return;
            var selector = JsonSerializer.Deserialize<UiControlSelector>(node.SelectorJson) ?? new UiControlSelector();
            selector.ConnectorId = SelectedConnectorId;
            await _selectorEngine.SaveSelectorAsync(selector).ConfigureAwait(false);
            await RefreshSavedSelectorsAsync().ConfigureAwait(false);
            await _dispatcher.InvokeAsync(() => SelectorStatus = "Selector saved.");
        }, msg => SelectorStatus = msg, "Save selector");

    [RelayCommand]
    private Task RefreshSavedSelectorsAsync() =>
        RunSafeAsync(async () =>
        {
            var selectors = await _selectorEngine.GetSelectorsAsync(SelectedConnectorId).ConfigureAwait(false);
            await _dispatcher.InvokeAsync(() =>
            {
                SavedSelectors.Clear();
                foreach (var s in selectors)
                    SavedSelectors.Add(new UiSelectorViewModel(s));
            });
        }, msg => SelectorStatus = msg, "Refresh selectors");

    [RelayCommand]
    private Task ReplaySelectedExecutionAsync() =>
        RunSafeAsync(async () =>
        {
            if (SelectedExecution is null)
            {
                await _dispatcher.InvokeAsync(() => ReplayDetail = "Select an execution to replay.");
                return;
            }

            var replay = await _automationReplay.GetReplayAsync(SelectedExecution.ExecutionId).ConfigureAwait(false);
            if (replay is null)
            {
                await _dispatcher.InvokeAsync(() => ReplayDetail = "Replay data not found.");
                return;
            }

            var json = JsonSerializer.Serialize(replay, new JsonSerializerOptions { WriteIndented = true });
            await _dispatcher.InvokeAsync(() => ReplayDetail = json);
        }, msg => ReplayDetail = msg, "Execution replay");

    private static IEnumerable<ConnectorDiagnosticNodeViewModel> FlattenDiagnosticNodes(ConnectorDiagnosticNode node, int depth = 0)
    {
        yield return new ConnectorDiagnosticNodeViewModel(node, depth);
        foreach (var child in node.Children)
        {
            foreach (var flat in FlattenDiagnosticNodes(child, depth + 1))
                yield return flat;
        }
    }
}

public sealed class ConnectorValidationSummaryViewModel
{
    public ConnectorValidationSummaryViewModel(ConnectorValidationSummary summary)
    {
        ConnectorId = summary.ConnectorId;
        DisplayName = summary.DisplayName;
        TotalRuns = summary.TotalRuns;
        SuccessfulRuns = summary.SuccessfulRuns;
        FailedRuns = summary.FailedRuns;
        SuccessPercentage = summary.SuccessPercentage;
        AverageExecutionTimeMs = summary.AverageExecutionTimeMs;
        SuccessRateDisplay = $"{summary.SuccessPercentage:F0}%";
    }

    public string ConnectorId { get; }
    public string DisplayName { get; }
    public int TotalRuns { get; }
    public int SuccessfulRuns { get; }
    public int FailedRuns { get; }
    public double SuccessPercentage { get; }
    public double AverageExecutionTimeMs { get; }
    public string SuccessRateDisplay { get; }
}

public sealed class ConnectorDiagnosticNodeViewModel
{
    public ConnectorDiagnosticNodeViewModel(ConnectorDiagnosticNode node, int depth)
    {
        Depth = depth;
        Indent = new string(' ', depth * 2);
        Name = node.Name;
        ControlType = node.ControlType;
        AutomationId = node.AutomationId;
        BoundingRectangle = node.BoundingRectangle;
        SupportedPatterns = node.SupportedPatterns;
        SelectorJson = node.SelectorJson;
    }

    public int Depth { get; }
    public string Indent { get; }
    public string Name { get; }
    public string ControlType { get; }
    public string AutomationId { get; }
    public string BoundingRectangle { get; }
    public string SupportedPatterns { get; }
    public string SelectorJson { get; }
}

public sealed class UiSelectorViewModel
{
    public UiSelectorViewModel(UiControlSelector selector)
    {
        SelectorId = selector.SelectorId;
        Display = $"{selector.ControlType} | {selector.Name} | {selector.AutomationId}";
        Confidence = selector.Confidence;
    }

    public string SelectorId { get; }
    public string Display { get; }
    public double Confidence { get; }
}
