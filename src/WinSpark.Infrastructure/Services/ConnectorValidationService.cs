using System.Windows.Automation;
using WinSpark.Domain.Constants;
using WinSpark.Domain.Entities;
using WinSpark.Domain.Interfaces.Connectors;
using WinSpark.Domain.Interfaces.Engines;
using WinSpark.Domain.Interfaces.Repositories;
using WinSpark.Domain.Models.Connectors;
using WinSpark.Infrastructure.Connectors.WhatsApp;

namespace WinSpark.Infrastructure.Services;

public sealed class ConnectorValidationService : IConnectorValidationService
{
    private readonly IConnectorValidationRepository _validationRepository;
    private readonly IWindowDiscoveryEngine _discoveryEngine;
    private readonly IWhatsAppDiagnosticsRepository _diagnosticsRepository;
    private readonly IWhatsAppConnectorAnalytics _analytics;
    private readonly WhatsAppHarnessRunner _harnessRunner;
    private string? _lastRunId;

    public ConnectorValidationService(
        IApplicationConnectorRegistry connectorRegistry,
        IConnectorValidationRepository validationRepository,
        IWindowDiscoveryEngine discoveryEngine,
        IWhatsAppConnectorSandbox sandbox,
        IWhatsAppDiagnosticsRepository diagnosticsRepository,
        IWhatsAppConnectorAnalytics analytics)
    {
        _validationRepository = validationRepository;
        _discoveryEngine = discoveryEngine;
        _diagnosticsRepository = diagnosticsRepository;
        _analytics = analytics;
        _harnessRunner = new WhatsAppHarnessRunner(connectorRegistry, discoveryEngine, sandbox);
    }

    public Task<IReadOnlyList<ConnectorValidationRunResult>> RunWhatsAppHarnessAsync(CancellationToken cancellationToken = default) =>
        RunWhatsAppHarnessAsync(null, cancellationToken);

    public async Task<IReadOnlyList<ConnectorValidationRunResult>> RunWhatsAppHarnessAsync(string? userApprovedTestMessage, CancellationToken cancellationToken = default)
    {
        var runId = Guid.NewGuid().ToString("N");
        _lastRunId = runId;
        var testMessage = string.IsNullOrWhiteSpace(userApprovedTestMessage)
            ? "[winSpark validation insert]"
            : userApprovedTestMessage.Trim();
        var sendApproved = !string.IsNullOrWhiteSpace(userApprovedTestMessage);

        var steps = await _harnessRunner.RunAsync(runId, testMessage, sendApproved, cancellationToken).ConfigureAwait(false);
        var results = new List<ConnectorValidationRunResult>();

        foreach (var (result, evidence) in steps)
        {
            results.Add(result);
            await PersistAsync(result, evidence, cancellationToken).ConfigureAwait(false);
            if (!result.ProvenSuccess)
            {
                OcrFailureAnalytics.Record(
                    result.TestName,
                    result.FailureReason ?? evidence.EvidenceSummary,
                    WhatsAppOperationTrace.Instance.LastOcrConfidence,
                    WhatsAppOperationTrace.Instance.LastRegionConfidence,
                    WhatsAppOperationTrace.Instance.LastVerifyConfidence);
            }
            if (result.Status == HarnessStepStatus.Fail)
                await CaptureDiagnosticsAsync(runId, result.TestName, result.FailureReason ?? evidence.EvidenceSummary, cancellationToken).ConfigureAwait(false);
        }

        return results;
    }

    public async Task<IReadOnlyList<ConnectorValidationRunResult>> GetLastHarnessRunAsync(CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(_lastRunId))
            return [];

        var all = await _validationRepository.GetByRunIdAsync(_lastRunId, cancellationToken).ConfigureAwait(false);
        return all.Select(Map).ToList();
    }

    public async Task<ProductionHarnessReport> RunWhatsAppProductionHarnessAsync(int runCount = 20, CancellationToken cancellationToken = default)
    {
        const string testMessage = "[winspark production]";
        var capabilityTotals = new Dictionary<string, (int proven, int total)>(StringComparer.OrdinalIgnoreCase);
        var provenRuns = 0;

        for (var i = 0; i < runCount; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var results = await RunWhatsAppHarnessAsync(testMessage, cancellationToken).ConfigureAwait(false);
            var actionable = results.Where(r => r.Status is not (HarnessStepStatus.Skipped or HarnessStepStatus.PrerequisiteMissing)).ToList();
            if (actionable.Count > 0 && actionable.All(r => r.ProvenSuccess))
                provenRuns++;

            foreach (var step in actionable)
            {
                var cap = MapCapability(step.TestName);
                if (!capabilityTotals.TryGetValue(cap, out var tally))
                    tally = (0, 0);
                capabilityTotals[cap] = (tally.proven + (step.ProvenSuccess ? 1 : 0), tally.total + 1);
            }
        }

        var rates = capabilityTotals.ToDictionary(
            kv => kv.Key,
            kv => kv.Value.total == 0 ? 0 : kv.Value.proven * 100.0 / kv.Value.total);

        var provenRate = runCount == 0 ? 0 : provenRuns * 100.0 / runCount;
        return new ProductionHarnessReport
        {
            TotalRuns = runCount,
            ProvenRuns = provenRuns,
            ProvenRate = provenRate,
            CapabilityProvenRates = rates,
            Summary = $"Production harness: {provenRuns}/{runCount} fully proven ({provenRate:F0}%) — PROVEN evidence only"
        };
    }

    public string? GetLastRunId() => _lastRunId;

    private static string MapCapability(string testName) => testName switch
    {
        "Detect WhatsApp" => "Detect",
        "Read Messages" => "Read",
        "Find Input" => "Input",
        "Insert Message" => "Write",
        "Send Message" => "Send",
        "Verify Message" or "Validate Fingerprint" or "Record Evidence" => "Verify",
        _ => testName
    };

    public async Task<IReadOnlyList<ConnectorValidationSummary>> GetValidationSummariesAsync(CancellationToken cancellationToken = default)
    {
        var all = await _validationRepository.GetRecentAsync(limit: 500, cancellationToken: cancellationToken).ConfigureAwait(false);
        return all
            .GroupBy(r => r.ConnectorId, StringComparer.OrdinalIgnoreCase)
            .Select(g =>
            {
                var scored = g.Where(x => x.StepStatus != nameof(HarnessStepStatus.PrerequisiteMissing) && x.StepStatus != nameof(HarnessStepStatus.Skipped)).ToList();
                var total = scored.Count;
                var proven = scored.Count(x => x.ProvenSuccess);
                return new ConnectorValidationSummary
                {
                    ConnectorId = g.Key,
                    DisplayName = g.Key,
                    TotalRuns = total,
                    SuccessfulRuns = proven,
                    FailedRuns = total - proven,
                    SuccessPercentage = total == 0 ? 0 : proven * 100.0 / total,
                    AverageExecutionTimeMs = scored.Count == 0 ? 0 : scored.Average(x => x.ExecutionTimeMs)
                };
            })
            .OrderBy(s => s.ConnectorId)
            .ToList();
    }

    private async Task CaptureDiagnosticsAsync(string runId, string testName, string failurePoint, CancellationToken cancellationToken)
    {
        var window = _discoveryEngine.CurrentSnapshot?.Windows.FirstOrDefault(w =>
            w.ProcessName.Contains("WhatsApp", StringComparison.OrdinalIgnoreCase));
        var title = window?.Title ?? string.Empty;
        var tree = "{}";

        if (window is not null)
        {
            try
            {
                tree = await Task.Run(() =>
                {
                    var root = AutomationElement.FromHandle(new IntPtr(window.Handle));
                    return root is null ? "{}" : WhatsAppUiAutomation.CaptureTreeSnapshot(root);
                }, cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                tree = "{\"error\":\"tree capture failed\"}";
            }
        }

        await _diagnosticsRepository.InsertAsync(new WhatsAppDiagnosticEntity
        {
            RunId = runId,
            TestName = testName,
            WindowTitle = title,
            TreeSnapshotJson = tree,
            FailurePoint = failurePoint
        }, cancellationToken).ConfigureAwait(false);
    }

    private async Task PersistAsync(ConnectorValidationRunResult result, CapabilityEvidence evidence, CancellationToken cancellationToken)
    {
        await _validationRepository.InsertAsync(new ConnectorValidationResultEntity
        {
            ConnectorId = result.ConnectorId,
            TestName = result.TestName,
            Success = result.Success,
            ClaimedSuccess = result.ClaimedSuccess,
            ProvenSuccess = result.ProvenSuccess,
            FailureReason = result.FailureReason,
            ExecutionTimeMs = result.ExecutionTimeMs,
            StepStatus = result.Status.ToString(),
            SelectorUsed = result.SelectorUsed,
            StrategyUsed = result.StrategyUsed,
            EvidenceJson = CapabilityEvidenceEvaluator.ToJson(evidence),
            RunId = result.RunId,
            RanAtUtc = result.RanAtUtc
        }, cancellationToken).ConfigureAwait(false);

        if (result.Status is not (HarnessStepStatus.Skipped or HarnessStepStatus.PrerequisiteMissing))
            await _analytics.RecordOperationWithEvidenceAsync(evidence, result.StrategyUsed, cancellationToken).ConfigureAwait(false);
    }

    private static ConnectorValidationRunResult Map(ConnectorValidationResultEntity e)
    {
        var evidence = CapabilityEvidenceEvaluator.FromJson(e.EvidenceJson);
        return new ConnectorValidationRunResult
        {
            ConnectorId = e.ConnectorId,
            TestName = e.TestName,
            RunId = e.RunId ?? string.Empty,
            Success = e.Success,
            ClaimedSuccess = e.ClaimedSuccess,
            ProvenSuccess = e.ProvenSuccess,
            Status = Enum.TryParse<HarnessStepStatus>(e.StepStatus, out var s) ? s : HarnessStepStatus.Fail,
            FailureReason = e.FailureReason,
            EvidenceSummary = evidence?.EvidenceSummary ?? e.FailureReason,
            ExecutionTimeMs = e.ExecutionTimeMs,
            SelectorUsed = e.SelectorUsed,
            StrategyUsed = e.StrategyUsed,
            RanAtUtc = e.RanAtUtc
        };
    }
}
