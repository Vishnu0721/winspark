using System.Diagnostics;
using WinSpark.Domain.Constants;
using WinSpark.Domain.Interfaces.Connectors;
using WinSpark.Domain.Interfaces.Engines;
using WinSpark.Domain.Interfaces.Repositories;
using WinSpark.Domain.Models.Connectors;
using WinSpark.Infrastructure.Connectors.WhatsApp;
using WinSpark.Infrastructure.Vision;

namespace WinSpark.Infrastructure.Services;

public sealed class CertificationHarnessService : ICertificationHarnessService
{
    private const string CertificationMessage = "[winspark certification]";

    private static readonly (string Name, double Min)[] Thresholds =
    [
        ("Detect", 99), ("Read", 95), ("Input", 95),
        ("Write", 95), ("Send", 95), ("Verify", 90)
    ];

    private readonly IConnectorValidationService _validation;
    private readonly IReliabilityFailureClusterService _clusterService;
    private readonly IUnifiedSelectorRepository _selectorRepository;
    private readonly IWindowDiscoveryEngine _discoveryEngine;
    private readonly IWhatsAppVisualLayoutService _layoutService;

    public CertificationHarnessService(
        IConnectorValidationService validation,
        IReliabilityFailureClusterService clusterService,
        IUnifiedSelectorRepository selectorRepository,
        IWindowDiscoveryEngine discoveryEngine,
        IWhatsAppVisualLayoutService layoutService)
    {
        _validation = validation;
        _clusterService = clusterService;
        _selectorRepository = selectorRepository;
        _discoveryEngine = discoveryEngine;
        _layoutService = layoutService;
    }

    public ProductionCertificationReport? GetLastReport() => CertificationRunStore.GetLastReport();

    public async Task<ProductionCertificationReport> RunCertificationAsync(
        int runCount = 100,
        IProgress<int>? progress = null,
        CancellationToken cancellationToken = default)
    {
        CertificationRunStore.Clear();
        var runs = new List<CertificationRunRecord>();
        var capabilityTotals = NewCapabilityTotals();

        for (var i = 1; i <= runCount; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var sw = Stopwatch.StartNew();
            var retryCount = 0;
            IReadOnlyList<ConnectorValidationRunResult> results;

            do
            {
                results = await _validation.RunWhatsAppHarnessAsync(CertificationMessage, cancellationToken).ConfigureAwait(false);
                if (!CertificationRetryPolicy.IsRetryable(results) || retryCount >= CertificationRetryPolicy.MaxRetries)
                    break;
                retryCount++;
                await Task.Delay(400, cancellationToken).ConfigureAwait(false);
            }
            while (true);

            sw.Stop();
            var record = BuildRunRecord(i, results, sw.Elapsed.TotalMilliseconds, retryCount);
            runs.Add(record);
            CertificationRunStore.AddRun(record);
            AccumulateCapabilities(capabilityTotals, results);
            RecordRegionOutcomes();
            RecordSendPathOutcomes(results);
            progress?.Report(i);
        }

        var scores = BuildCapabilityScores(capabilityTotals, runCount);
        var provenRuns = runs.Count(r => r.Pass);
        var blocking = FindBlockingCapability(scores);
        var isCertified = provenRuns == runCount && blocking is null && MeetsAllThresholds(scores);

        var report = new ProductionCertificationReport
        {
            TotalRuns = runCount,
            ProvenRuns = provenRuns,
            ProvenRate = runCount == 0 ? 0 : provenRuns * 100.0 / runCount,
            CapabilityScores = scores,
            IsCertified = isCertified,
            BlockingCapability = blocking,
            AverageDurationMs = runs.Count == 0 ? 0 : runs.Average(r => r.DurationMs),
            TopFailures = BuildTopFailures(runs),
            TopFailureClusters = _clusterService.GetTopClusters(5),
            SelectorEffectiveness = await BuildSelectorEffectivenessAsync(cancellationToken).ConfigureAwait(false),
            OcrRegionEffectiveness = CertificationRunStore.GetRegionEffectiveness(),
            SendPathCertification = CertificationRunStore.GetSendPathCertification(),
            Runs = runs,
            Summary = isCertified
                ? $"CERTIFIED — {provenRuns}/{runCount} runs proven with all capability thresholds met"
                : blocking is not null
                    ? $"NOT CERTIFIED — blocking capability: {blocking} ({FormatCapabilityLine(scores)})"
                    : $"NOT CERTIFIED — {provenRuns}/{runCount} fully proven ({FormatCapabilityLine(scores)})"
        };

        CertificationRunStore.SetLastReport(report);
        return report;
    }

    private CertificationRunRecord BuildRunRecord(
        int runNumber,
        IReadOnlyList<ConnectorValidationRunResult> results,
        double durationMs,
        int retryCount)
    {
        var actionable = results
            .Where(r => r.Status is not (HarnessStepStatus.Skipped or HarnessStepStatus.PrerequisiteMissing))
            .ToList();
        var pass = actionable.Count > 0 && actionable.All(r => r.ProvenSuccess);
        var failed = actionable.FirstOrDefault(r => !r.ProvenSuccess);
        var capResults = actionable.ToDictionary(r => MapCapability(r.TestName), r => r.ProvenSuccess, StringComparer.OrdinalIgnoreCase);

        RootCauseSummary? rootCause = null;
        if (!pass && failed is not null)
        {
            var cluster = _clusterService.ClassifyFailure(
                failed.TestName,
                failed.FailureReason ?? failed.EvidenceSummary,
                WhatsAppOperationTrace.Instance.LastOcrConfidence,
                WhatsAppOperationTrace.Instance.LastVerifyConfidence);

            var window = _discoveryEngine.CurrentSnapshot?.Windows.FirstOrDefault(w =>
                w.ProcessName.Contains("WhatsApp", StringComparison.OrdinalIgnoreCase));

            rootCause = new RootCauseSummary
            {
                Strategy = WhatsAppOperationTrace.Instance.LastInputStrategy
                             ?? WhatsAppOperationTrace.Instance.SendMethod
                             ?? WhatsAppOperationTrace.Instance.StrategyUsed
                             ?? string.Empty,
                Selector = WhatsAppOperationTrace.Instance.SelectorUsed ?? failed.SelectorUsed ?? string.Empty,
                OcrConfidence = WhatsAppOperationTrace.Instance.LastOcrConfidence,
                VerificationConfidence = WhatsAppOperationTrace.Instance.LastVerifyConfidence,
                ChatFingerprint = WhatsAppOperationTrace.Instance.BeforeFingerprint?.ChatName ?? string.Empty,
                WindowState = window is null ? "unavailable" : $"{window.Title} | active={window.IsActive}",
                FailureCluster = cluster,
                Summary = $"{cluster}: {failed.TestName} — {failed.FailureReason ?? failed.EvidenceSummary}"
            };
        }

        return new CertificationRunRecord
        {
            RunNumber = runNumber,
            Pass = pass,
            Evidence = pass ? "All steps proven" : failed?.EvidenceSummary ?? "Unknown failure",
            DurationMs = durationMs,
            FailureReason = failed?.FailureReason ?? failed?.EvidenceSummary,
            FailedStep = failed?.TestName,
            RetryCount = retryCount,
            RootCause = rootCause,
            CapabilityResults = capResults
        };
    }

    private void RecordRegionOutcomes()
    {
        var window = _discoveryEngine.CurrentSnapshot?.Windows.FirstOrDefault(w =>
            w.ProcessName.Contains("WhatsApp", StringComparison.OrdinalIgnoreCase));
        if (window is null) return;

        var (w, h) = WindowCaptureNative.GetWindowSize(window.Handle);
        if (w <= 0 || h <= 0) return;

        var layout = _layoutService.GetLayout(w, h);
        var ocrOk = WhatsAppOperationTrace.Instance.LastOcrConfidence >= 55;
        foreach (var region in layout.Regions)
        {
            var success = ocrOk && region.Value.Confidence >= 55;
            CertificationRunStore.RecordRegionOutcome(region.Key, success, region.Value.Confidence);
        }
    }

    private static void RecordSendPathOutcomes(IReadOnlyList<ConnectorValidationRunResult> results)
    {
        var send = results.FirstOrDefault(r => r.TestName == "Send Message");
        var verify = results.FirstOrDefault(r => r.TestName == "Verify Message");
        if (send is null || send.Status == HarnessStepStatus.Skipped)
            return;

        var path = ResolveSendPath();
        CertificationRunStore.RecordSendPath(path, send.ProvenSuccess, verify?.ProvenSuccess == true);
    }

    private static string ResolveSendPath()
    {
        var method = WhatsAppOperationTrace.Instance.SendMethod ?? string.Empty;
        if (method.Contains("Keyboard", StringComparison.OrdinalIgnoreCase) ||
            WhatsAppOperationTrace.Instance.LastInputStrategy == WhatsAppKeyboardAutomation.StrategyName)
            return "Keyboard Send";

        if (method.Contains("Uia", StringComparison.OrdinalIgnoreCase))
            return "UIA Send";

        return "Unknown Send";
    }

    private async Task<IReadOnlyList<SelectorEffectivenessEntry>> BuildSelectorEffectivenessAsync(CancellationToken cancellationToken)
    {
        await _selectorRepository.EnsureMigratedAsync(cancellationToken).ConfigureAwait(false);
        var selectors = await _selectorRepository
            .GetOrderedAsync(WinSparkConstants.WhatsAppConnectorId, cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        return selectors.Select(s =>
        {
            var total = s.SuccessCount + s.FailureCount;
            var successPct = total == 0 ? 50 : s.SuccessCount * 100.0 / total;
            var failPct = 100 - successPct;
            return new SelectorEffectivenessEntry
            {
                SelectorId = s.SelectorId,
                Purpose = s.Purpose,
                SuccessPercent = successPct,
                FailurePercent = failPct,
                AverageConfidence = s.Confidence,
                Recommendation = successPct >= 80 ? "Keep" : successPct >= 50 ? "Retry" : "Retire"
            };
        }).OrderByDescending(e => e.SuccessPercent).ToList();
    }

    private static Dictionary<string, (int proven, int total)> NewCapabilityTotals() =>
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["Detect"] = (0, 0), ["Read"] = (0, 0), ["Input"] = (0, 0),
            ["Write"] = (0, 0), ["Send"] = (0, 0), ["Verify"] = (0, 0)
        };

    private static void AccumulateCapabilities(
        Dictionary<string, (int proven, int total)> totals,
        IReadOnlyList<ConnectorValidationRunResult> results)
    {
        foreach (var step in results.Where(r => r.Status is not (HarnessStepStatus.Skipped or HarnessStepStatus.PrerequisiteMissing)))
        {
            var cap = MapCapability(step.TestName);
            if (!totals.TryGetValue(cap, out var t))
                t = (0, 0);
            totals[cap] = (t.proven + (step.ProvenSuccess ? 1 : 0), t.total + 1);
        }
    }

    private static CapabilityReliabilityScores BuildCapabilityScores(
        Dictionary<string, (int proven, int total)> totals, int runCount) =>
        new()
        {
            DetectReliability = Rate(totals, "Detect"),
            ReadReliability = Rate(totals, "Read"),
            InputReliability = Rate(totals, "Input"),
            WriteReliability = Rate(totals, "Write"),
            SendReliability = Rate(totals, "Send"),
            VerifyReliability = Rate(totals, "Verify"),
            SampleCount = runCount
        };

    private static double Rate(Dictionary<string, (int proven, int total)> totals, string cap) =>
        totals.TryGetValue(cap, out var t) && t.total > 0 ? t.proven * 100.0 / t.total : 0;

    private static bool MeetsAllThresholds(CapabilityReliabilityScores scores)
    {
        var map = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase)
        {
            ["Detect"] = scores.DetectReliability,
            ["Read"] = scores.ReadReliability,
            ["Input"] = scores.InputReliability,
            ["Write"] = scores.WriteReliability,
            ["Send"] = scores.SendReliability,
            ["Verify"] = scores.VerifyReliability
        };
        return Thresholds.All(t => map.TryGetValue(t.Name, out var v) && v >= t.Min);
    }

    private static string? FindBlockingCapability(CapabilityReliabilityScores scores)
    {
        var map = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase)
        {
            ["Detect"] = scores.DetectReliability,
            ["Read"] = scores.ReadReliability,
            ["Input"] = scores.InputReliability,
            ["Write"] = scores.WriteReliability,
            ["Send"] = scores.SendReliability,
            ["Verify"] = scores.VerifyReliability
        };
        foreach (var (name, min) in Thresholds)
        {
            if (map.TryGetValue(name, out var v) && v < min)
                return $"{name} {v:F0}%<{min:F0}%";
        }
        return null;
    }

    private static IReadOnlyList<FailureReasonStat> BuildTopFailures(List<CertificationRunRecord> runs)
    {
        var failed = runs.Where(r => !r.Pass && !string.IsNullOrWhiteSpace(r.FailureReason)).ToList();
        if (failed.Count == 0) return [];

        return failed
            .GroupBy(r => r.RootCause?.FailureCluster ?? r.FailedStep ?? "Unknown")
            .OrderByDescending(g => g.Count())
            .Take(5)
            .Select(g => new FailureReasonStat
            {
                Reason = g.Key,
                Count = g.Count(),
                Percentage = g.Count() * 100.0 / failed.Count
            })
            .ToList();
    }

    private static string FormatCapabilityLine(CapabilityReliabilityScores s) => s.FormatLine();

    private static string MapCapability(string testName) => testName switch
    {
        "Detect WhatsApp" or "Read State" or "Chat Prerequisites" or "Capture Fingerprint" => "Detect",
        "Read Messages" => "Read",
        "Find Input Box" => "Input",
        "Insert Message" => "Write",
        "Send Message" => "Send",
        "Verify Message" or "Validate Fingerprint" or "Record Evidence" => "Verify",
        _ => testName
    };
}
