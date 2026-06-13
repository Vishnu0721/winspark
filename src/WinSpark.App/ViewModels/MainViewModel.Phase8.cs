using System.Collections.ObjectModel;
using System.Text.Json;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinSpark.Domain.Interfaces.Connectors;
using WinSpark.Domain.Interfaces.Repositories;
using WinSpark.Domain.Models.Connectors;

namespace WinSpark.App.ViewModels;

public partial class MainViewModel
{
    private IWhatsAppConnectorSandbox _whatsAppSandbox = null!;
    private IWhatsAppConnectorAnalytics _whatsAppAnalytics = null!;
    private IWhatsAppDiagnosticsRepository _whatsAppDiagnostics = null!;

    [ObservableProperty] private string _whatsAppAnalyticsSummary = string.Empty;
    [ObservableProperty] private string _sandboxStatus = "Connector sandbox ready.";
    [ObservableProperty] private string _selectedDiagnosticJson = string.Empty;
    [ObservableProperty] private WhatsAppDiagnosticItemViewModel? _selectedWhatsAppDiagnostic;

    partial void OnSelectedWhatsAppDiagnosticChanged(WhatsAppDiagnosticItemViewModel? value) =>
        _ = ViewWhatsAppDiagnosticAsync(value);

    public ObservableCollection<HarnessStepViewModel> HarnessSteps { get; } = [];
    public ObservableCollection<WhatsAppSelectorItemViewModel> LearnedSelectors { get; } = [];
    public ObservableCollection<WhatsAppDiagnosticItemViewModel> WhatsAppDiagnosticCaptures { get; } = [];

    private void InitializePhase8(
        IWhatsAppConnectorSandbox whatsAppSandbox,
        IWhatsAppConnectorAnalytics whatsAppAnalytics,
        IWhatsAppDiagnosticsRepository whatsAppDiagnostics)
    {
        _whatsAppSandbox = whatsAppSandbox;
        _whatsAppAnalytics = whatsAppAnalytics;
        _whatsAppDiagnostics = whatsAppDiagnostics;
    }

    private async Task InitializePhase8Async()
    {
        await RefreshWhatsAppAnalyticsAsync().ConfigureAwait(false);
        await RefreshWhatsAppDiagnosticsAsync().ConfigureAwait(false);
    }

    [RelayCommand]
    private Task RunWhatsAppValidationHarnessAsync() =>
        RunSafeAsync(async () =>
        {
            var approvedMessage = GetHarnessTestMessage();
            var results = await _connectorValidation.RunWhatsAppHarnessAsync(approvedMessage).ConfigureAwait(false);
            await _dispatcher.InvokeAsync(() =>
            {
                HarnessSteps.Clear();
                foreach (var r in results)
                    HarnessSteps.Add(new HarnessStepViewModel(r));
                var actionable = results.Where(r => r.Status is not (HarnessStepStatus.Skipped or HarnessStepStatus.PrerequisiteMissing)).ToList();
                var proven = actionable.Count(r => r.ProvenSuccess);
                var allProven = actionable.Count > 0 && actionable.All(r => r.ProvenSuccess);
                ValidationDashboardStatus = allProven
                    ? $"Harness PASS: all {actionable.Count} steps proven at {DateTime.Now:HH:mm:ss}"
                    : $"Harness: {proven}/{actionable.Count} steps proven — partial success not counted at {DateTime.Now:HH:mm:ss}";
                UpdatePendingVerificationFromTrace();
            });
            await RefreshValidationDashboardAsync().ConfigureAwait(false);
            await RefreshReliabilityHealthAsync().ConfigureAwait(false);
            await RefreshWhatsAppAnalyticsAsync().ConfigureAwait(false);
            await RefreshWhatsAppDiagnosticsAsync().ConfigureAwait(false);
            await RefreshReliabilityDashboardAsync().ConfigureAwait(false);
            await RefreshSuggestedSelectorsAsync().ConfigureAwait(false);
        }, msg => ValidationDashboardStatus = msg, "WhatsApp harness");

    [RelayCommand]
    private Task RefreshWhatsAppAnalyticsAsync() =>
        RunSafeAsync(async () =>
        {
            var report = await _whatsAppAnalytics.GetReportAsync().ConfigureAwait(false);
            await _dispatcher.InvokeAsync(() =>
                WhatsAppAnalyticsSummary = report.Summary +
                    $" | Read {report.ReadSuccessRate:F0}% Write {report.WriteSuccessRate:F0}% Verify {report.VerifySuccessRate:F0}% Harness {report.OverallHarnessRate:F0}%");
        }, _ => { }, "WhatsApp analytics");

    [RelayCommand]
    private Task RefreshWhatsAppDiagnosticsAsync() =>
        RunSafeAsync(async () =>
        {
            var items = await _whatsAppDiagnostics.GetRecentAsync(30).ConfigureAwait(false);
            await _dispatcher.InvokeAsync(() =>
            {
                WhatsAppDiagnosticCaptures.Clear();
                foreach (var d in items)
                    WhatsAppDiagnosticCaptures.Add(new WhatsAppDiagnosticItemViewModel(d));
            });
        }, _ => { }, "WhatsApp diagnostics");

    [RelayCommand]
    private async Task ViewWhatsAppDiagnosticAsync(WhatsAppDiagnosticItemViewModel? item)
    {
        if (item is null) return;
        await _dispatcher.InvokeAsync(() =>
            SelectedDiagnosticJson = JsonSerializer.Serialize(new
            {
                item.TestName,
                item.WindowTitle,
                item.FailurePoint,
                item.CapturedAtDisplay,
                tree = item.TreeSnapshotJson
            }, new JsonSerializerOptions { WriteIndented = true }));
    }

    [RelayCommand]
    private async Task CopyWhatsAppDiagnosticAsync(WhatsAppDiagnosticItemViewModel? item)
    {
        if (item is null) return;
        await _dispatcher.InvokeAsync(() => Clipboard.SetText(item.TreeSnapshotJson));
    }

    [RelayCommand]
    private Task SandboxReadMessagesAsync() => RunSandboxAsync("Read Messages", () => _whatsAppSandbox.ReadMessagesAsync());

    [RelayCommand]
    private Task SandboxFindInputAsync() => RunSandboxAsync("Find Input", () => _whatsAppSandbox.FindInputAsync());

    [RelayCommand]
    private Task SandboxInsertTextAsync() =>
        RunSandboxAsync("Insert", () => _whatsAppSandbox.InsertTextAsync("[winSpark sandbox test]"));

    [RelayCommand]
    private Task SandboxVerifyMessageAsync() =>
        RunSandboxAsync("Verify", () => _whatsAppSandbox.VerifyMessageAsync("[winSpark sandbox test]"));

    [RelayCommand]
    private Task SandboxCheckPrerequisitesAsync() =>
        RunSafeAsync(async () =>
        {
            var prereq = await _whatsAppSandbox.CheckPrerequisitesAsync().ConfigureAwait(false);
            await _dispatcher.InvokeAsync(() =>
                SandboxStatus = prereq.IsMet
                    ? $"✓ {prereq.Message}"
                    : $"⚠ {prereq.Message}");
        }, msg => SandboxStatus = msg, "Prerequisites");

    private Task RunSandboxAsync(string label, Func<Task<WhatsAppSandboxResult>> action) =>
        RunSafeAsync(async () =>
        {
            var result = await action().ConfigureAwait(false);
            await RefreshWhatsAppAnalyticsAsync().ConfigureAwait(false);
            await _dispatcher.InvokeAsync(() =>
                SandboxStatus = $"{label}: {(result.Success ? "OK" : "FAIL")} ({result.DurationMs:F0}ms) — {result.Message}" +
                                (string.IsNullOrWhiteSpace(result.StrategyUsed) ? "" : $" [{result.StrategyUsed}]"));
        }, msg => SandboxStatus = msg, label);
}

public sealed class HarnessStepViewModel
{
    public HarnessStepViewModel(ConnectorValidationRunResult result)
    {
        TestName = result.TestName;
        Status = result.Status;
        ProvenSuccess = result.ProvenSuccess;
        ClaimedSuccess = result.ClaimedSuccess;
        StatusDisplay = result.Status switch
        {
            HarnessStepStatus.Pass when result.ProvenSuccess => "PROVEN",
            HarnessStepStatus.Pass => "CLAIMED",
            HarnessStepStatus.Fail => "FAIL",
            HarnessStepStatus.Skipped => "SKIPPED",
            HarnessStepStatus.PrerequisiteMissing => "PREREQ",
            _ => "?"
        };
        DurationMs = result.ExecutionTimeMs;
        DurationDisplay = result.ExecutionTimeMs > 0 ? $"{result.ExecutionTimeMs:F0}" : "—";
        SelectorUsed = result.SelectorUsed ?? "—";
        StrategyUsed = result.StrategyUsed ?? "—";
        EvidenceSummary = result.EvidenceSummary ?? string.Empty;
        FailureReason = result.FailureReason ?? string.Empty;
        LineDisplay = $"{TestName,-22} {StatusDisplay,-8} {DurationDisplay,6} ms";
    }

    public string TestName { get; }
    public HarnessStepStatus Status { get; }
    public bool ProvenSuccess { get; }
    public bool ClaimedSuccess { get; }
    public string StatusDisplay { get; }
    public double DurationMs { get; }
    public string DurationDisplay { get; }
    public string SelectorUsed { get; }
    public string StrategyUsed { get; }
    public string EvidenceSummary { get; }
    public string FailureReason { get; }
    public string LineDisplay { get; }
}

public sealed class WhatsAppDiagnosticItemViewModel
{
    public WhatsAppDiagnosticItemViewModel(Domain.Entities.WhatsAppDiagnosticEntity entity)
    {
        DiagnosticId = entity.DiagnosticId;
        TestName = entity.TestName;
        WindowTitle = entity.WindowTitle;
        FailurePoint = entity.FailurePoint;
        TreeSnapshotJson = entity.TreeSnapshotJson;
        CapturedAtDisplay = entity.CapturedAtUtc.ToLocalTime().ToString("HH:mm:ss");
    }

    public string DiagnosticId { get; }
    public string TestName { get; }
    public string WindowTitle { get; }
    public string FailurePoint { get; }
    public string TreeSnapshotJson { get; }
    public string CapturedAtDisplay { get; }
}

public sealed class WhatsAppSelectorItemViewModel
{
    public string Display { get; init; } = string.Empty;
    public double Confidence { get; init; }
}
