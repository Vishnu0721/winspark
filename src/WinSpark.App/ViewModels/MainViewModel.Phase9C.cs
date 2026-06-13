using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinSpark.Domain.Interfaces.Connectors;

namespace WinSpark.App.ViewModels;

public partial class MainViewModel
{
    private ICertificationHarnessService _certificationHarness = null!;

    [ObservableProperty] private string _phase9CCompletionStatus = string.Empty;
    [ObservableProperty] private string _certificationStatus = "Certification not run.";
    [ObservableProperty] private string _productionScorecardSummary = string.Empty;
    [ObservableProperty] private string _sendPathCertificationSummary = string.Empty;
    [ObservableProperty] private string _weakestOcrRegion = string.Empty;

    public ObservableCollection<FailureReasonViewModel> FailureClusters { get; } = [];

    private void InitializePhase9C(ICertificationHarnessService certificationHarness)
    {
        _certificationHarness = certificationHarness;
    }

    [RelayCommand]
    private Task RunCertificationAsync() =>
        RunSafeAsync(async () =>
        {
            await _dispatcher.InvokeAsync(() => CertificationStatus = "Certification run 0/100…");
            var progress = new Progress<int>(run =>
                _dispatcher.InvokeAsync(() => CertificationStatus = $"Certification run {run}/100…"));
            var report = await _certificationHarness.RunCertificationAsync(100, progress).ConfigureAwait(false);
            await _dispatcher.InvokeAsync(() =>
            {
                CertificationStatus = report.Summary;
                ProductionScorecardSummary =
                    $"Scorecard — {report.CapabilityScores.FormatLine()} | Avg {report.AverageDurationMs:F0}ms | {report.ProvenRuns}/{report.TotalRuns} proven";
                SendPathCertificationSummary = report.SendPathCertification.Count == 0
                    ? "Send path: no send attempts recorded"
                    : string.Join(" | ", report.SendPathCertification.Select(p =>
                        $"{p.Path} send {p.SendSuccessPercent:F0}% verify {p.VerifySuccessPercent:F0}%"));
                WeakestOcrRegion = report.OcrRegionEffectiveness.FirstOrDefault()?.Region ?? "n/a";

                FailureClusters.Clear();
                foreach (var cluster in report.TopFailureClusters)
                    FailureClusters.Add(new FailureReasonViewModel(cluster));
            });
            await RefreshReliabilityDashboardAsync().ConfigureAwait(false);
            await RefreshValidationDashboardAsync().ConfigureAwait(false);
        }, msg => CertificationStatus = msg, "Certification harness");
}
