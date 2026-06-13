using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinSpark.Domain.Constants;
using WinSpark.Domain.Interfaces.Connectors;
using WinSpark.Domain.Interfaces.Repositories;
using WinSpark.Domain.Models.Connectors;

namespace WinSpark.App.ViewModels;

public partial class MainViewModel
{
    private IReliabilityDashboardService _reliabilityDashboard = null!;
    private IUnifiedSelectorRepository _unifiedSelectorRepository = null!;

    [ObservableProperty] private string _reliabilityDashboardSummary = "Reliability metrics not loaded.";
    [ObservableProperty] private string _reliabilityTrend24h = string.Empty;
    [ObservableProperty] private string _reliabilityTrend7d = string.Empty;
    [ObservableProperty] private string _reliabilityTrend30d = string.Empty;
    [ObservableProperty] private string _acceptanceTestStatus = "Acceptance: run 100+ harness iterations to measure completion.";
    [ObservableProperty] private bool _whatsAppUserApprovedSendEnabled;
    [ObservableProperty] private string _whatsAppUserApprovedTestMessage = string.Empty;
    [ObservableProperty] private string _suggestedSelectorStatus = string.Empty;
    [ObservableProperty] private SuggestedSelectorViewModel? _selectedSuggestedSelector;

    public ObservableCollection<FailureReasonViewModel> TopFailureReasons { get; } = [];
    public ObservableCollection<SuggestedSelectorViewModel> SuggestedReplacementSelectors { get; } = [];

    private void InitializePhase9(
        IReliabilityDashboardService reliabilityDashboard,
        IUnifiedSelectorRepository unifiedSelectorRepository)
    {
        _reliabilityDashboard = reliabilityDashboard;
        _unifiedSelectorRepository = unifiedSelectorRepository;
    }

    private async Task InitializePhase9Async()
    {
        await RefreshReliabilityDashboardAsync().ConfigureAwait(false);
        await RefreshSuggestedSelectorsAsync().ConfigureAwait(false);
        var setting = await _settingsRepository.GetValueAsync(WinSparkConstants.SettingsWhatsAppUserApprovedSendTest).ConfigureAwait(false);
        await _dispatcher.InvokeAsync(() =>
            WhatsAppUserApprovedSendEnabled = bool.TryParse(setting, out var enabled) && enabled);
    }

    [RelayCommand]
    private Task RefreshReliabilityDashboardAsync() =>
        RunSafeAsync(async () =>
        {
            var report = await _reliabilityDashboard.GetDashboardAsync().ConfigureAwait(false);
            await _dispatcher.InvokeAsync(() =>
            {
                ReliabilityDashboardSummary = "Proven capability reliability (evidence required for each score)";
                CapabilityScores24h = report.Capabilities24h.FormatLine();
                ReliabilityTrend24h = $"24h — {report.Capabilities24h.FormatLine()}";
                ReliabilityTrend7d = $"7d — {report.Capabilities7d.FormatLine()}";
                ReliabilityTrend30d = $"30d — {report.Capabilities30d.FormatLine()}";
                ReliabilityAuditSummary =
                    $"Audit — Runs {report.Audit.TotalRuns} | Claimed {report.Audit.ClaimedSuccesses} | Proven {report.Audit.ProvenSuccesses} | Verified sends {report.Audit.VerifiedSends} | Failed sends {report.Audit.FailedSends} | False positives {report.Audit.FalsePositives}";
                StrategyReliabilitySummary = report.StrategyReliability24h.FormatLine();
                Phase96CompletionStatus = report.Phase96Completion.Summary;
                Phase9ACompletionStatus = report.Phase9ACompletion.Summary;
                Phase9BCompletionStatus = report.Phase9BCompletion.Summary;
                Phase9CCompletionStatus = report.Phase9CCompletion.Summary;
                CertificationStatus = report.CertificationStatus;

                TopFailureReasons.Clear();
                foreach (var reason in report.TopFailureReasons)
                    TopFailureReasons.Add(new FailureReasonViewModel(reason));

                OcrFailureCauses.Clear();
                foreach (var reason in report.OcrFailureCauses)
                    OcrFailureCauses.Add(new FailureReasonViewModel(reason));

                FailureClusters.Clear();
                foreach (var cluster in report.TopFailureClusters)
                    FailureClusters.Add(new FailureReasonViewModel(cluster));

                var caps = report.Capabilities24h;
                var allCapabilitiesProven = caps.DetectReliability >= 90 && caps.ReadReliability >= 90 &&
                    caps.InputReliability >= 90 && caps.WriteReliability >= 90 &&
                    caps.SendReliability >= 90 && caps.VerifyReliability >= 90;
                var targetsMet = report.ConsecutiveHarnessRuns >= 100 && report.ConsecutiveHarnessProvenRate >= 90 && allCapabilitiesProven;
                AcceptanceTestStatus = report.Phase9CCompletion.IsComplete
                    ? "PHASE 9C COMPLETE — production certified over 100 proven runs"
                    : report.Phase9BCompletion.IsComplete
                        ? "PHASE 9B COMPLETE — OCR-hardened reliability thresholds met over 100 proven runs"
                        : report.Phase9ACompletion.IsComplete
                            ? "PHASE 9A COMPLETE — OCR-enabled reliability thresholds met over 100 proven runs"
                            : report.Phase96Completion.IsComplete
                                ? "PHASE 9.6 COMPLETE — base send/verify thresholds met"
                                : report.ConsecutiveHarnessRuns >= 100
                                    ? $"Acceptance: {report.ConsecutiveHarnessProvenRate:F0}% proven — {report.Phase9CCompletion.Summary}"
                                    : $"Acceptance: {report.ConsecutiveHarnessRuns}/100 runs — Phase 9C: Detect>99% Read>95% Input>95% Write>95% Send>95% Verify>90%";
            });
        }, _ => { }, "Reliability dashboard");

    [RelayCommand]
    private Task RefreshSuggestedSelectorsAsync() =>
        RunSafeAsync(async () =>
        {
            var diagnostics = await _whatsAppDiagnostics.GetRecentAsync(5).ConfigureAwait(false);
            var latest = diagnostics.FirstOrDefault(d => !string.IsNullOrWhiteSpace(d.TreeSnapshotJson));
            if (latest is null)
            {
                await _dispatcher.InvokeAsync(() =>
                {
                    SuggestedReplacementSelectors.Clear();
                    SuggestedSelectorStatus = "No diagnostic trees available. Run harness after a failure.";
                });
                return;
            }

            await _unifiedSelectorRepository.EnsureMigratedAsync().ConfigureAwait(false);
            var suggestions = await _unifiedSelectorRepository
                .GetSuggestedReplacementsAsync(WinSparkConstants.WhatsAppConnectorId, latest.TreeSnapshotJson)
                .ConfigureAwait(false);

            await _dispatcher.InvokeAsync(() =>
            {
                SuggestedReplacementSelectors.Clear();
                foreach (var s in suggestions)
                    SuggestedReplacementSelectors.Add(new SuggestedSelectorViewModel(s));
                SuggestedSelectorStatus = suggestions.Count == 0
                    ? "No replacement selectors found in latest diagnostic tree."
                    : $"{suggestions.Count} suggested replacement selector(s) from latest failure.";
            });
        }, msg => SuggestedSelectorStatus = msg, "Suggested selectors");

    [RelayCommand]
    private Task AcceptSuggestedSelectorAsync(SuggestedSelectorViewModel? item) =>
        RunSafeAsync(async () =>
        {
            if (item is null) return;
            await _unifiedSelectorRepository.EnsureMigratedAsync().ConfigureAwait(false);
            await _unifiedSelectorRepository.UpsertAsync(item.Record).ConfigureAwait(false);
            await RefreshSavedSelectorsAsync().ConfigureAwait(false);
            await _dispatcher.InvokeAsync(() => SuggestedSelectorStatus = "Suggested selector saved to unified store.");
        }, msg => SuggestedSelectorStatus = msg, "Accept selector");

    partial void OnWhatsAppUserApprovedSendEnabledChanged(bool value) =>
        _ = RunSafeAsync(async () =>
        {
            await _settingsRepository.SetValueAsync(WinSparkConstants.SettingsWhatsAppUserApprovedSendTest, value.ToString()).ConfigureAwait(false);
        }, _ => { }, "Save send test setting");

    private string? GetHarnessTestMessage() =>
        WhatsAppUserApprovedSendEnabled && !string.IsNullOrWhiteSpace(WhatsAppUserApprovedTestMessage)
            ? WhatsAppUserApprovedTestMessage.Trim()
            : null;
}

public sealed class FailureReasonViewModel
{
    public FailureReasonViewModel(FailureReasonStat stat)
    {
        Reason = stat.Reason;
        Count = stat.Count;
        Percentage = stat.Percentage;
        Display = $"{stat.Reason} — {stat.Percentage:F0}% ({stat.Count})";
    }

    public string Reason { get; }
    public int Count { get; }
    public double Percentage { get; }
    public string Display { get; }
}

public sealed class SuggestedSelectorViewModel
{
    public SuggestedSelectorViewModel(UnifiedSelectorRecord record)
    {
        Record = record;
        var selector = record.ToUiSelector();
        Display = $"{record.Purpose}: {selector.ControlType} | {selector.Name} | {selector.AutomationId}";
        Confidence = record.Confidence;
    }

    public UnifiedSelectorRecord Record { get; }
    public string Display { get; }
    public double Confidence { get; }
}
