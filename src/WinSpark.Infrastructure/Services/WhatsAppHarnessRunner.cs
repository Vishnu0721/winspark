using System.Diagnostics;
using WinSpark.Domain.Constants;
using WinSpark.Domain.Interfaces.Connectors;
using WinSpark.Domain.Interfaces.Engines;
using WinSpark.Domain.Models.Connectors;
using WinSpark.Domain.Utilities;
using WinSpark.Infrastructure.Connectors.WhatsApp;

namespace WinSpark.Infrastructure.Services;

internal sealed class WhatsAppHarnessRunner
{
    private readonly IApplicationConnectorRegistry _connectorRegistry;
    private readonly IWindowDiscoveryEngine _discoveryEngine;
    private readonly IWhatsAppConnectorSandbox _sandbox;

    public WhatsAppHarnessRunner(
        IApplicationConnectorRegistry connectorRegistry,
        IWindowDiscoveryEngine discoveryEngine,
        IWhatsAppConnectorSandbox sandbox)
    {
        _connectorRegistry = connectorRegistry;
        _discoveryEngine = discoveryEngine;
        _sandbox = sandbox;
    }

    public async Task<IReadOnlyList<(ConnectorValidationRunResult Result, CapabilityEvidence Evidence)>> RunAsync(
        string runId,
        string testMessage,
        bool sendApproved,
        CancellationToken cancellationToken)
    {
        WhatsAppChatDetector.ClearChatReadyCache();

        var connector = _connectorRegistry.GetConnector(WinSparkConstants.WhatsAppConnectorId);
        var results = new List<(ConnectorValidationRunResult, CapabilityEvidence)>();

        async Task AddStep(string testName, Func<Task<(CapabilityEvidence evidence, HarnessStepStatus status, string? reason, double ms)>> test)
        {
            var sw = Stopwatch.StartNew();
            try
            {
                var (evidence, status, reason, ms) = await test().ConfigureAwait(false);
                sw.Stop();
                var result = BuildResult(testName, runId, evidence, status, reason, ms > 0 ? ms : sw.Elapsed.TotalMilliseconds);
                results.Add((result, evidence));
            }
            catch (Exception ex)
            {
                sw.Stop();
                var evidence = CapabilityEvidence.Fail(MapTestToCapability(testName), ex.Message);
                results.Add((BuildResult(testName, runId, evidence, HarnessStepStatus.Fail, ex.Message, sw.Elapsed.TotalMilliseconds), evidence));
            }
        }

        await AddStep("Detect WhatsApp", async () =>
        {
            await _discoveryEngine.DiscoverAsync(cancellationToken).ConfigureAwait(false);
            var window = _discoveryEngine.CurrentSnapshot?.Windows
                .Where(w => WhatsAppWindowTitles.IsObservationTarget(w.ProcessName, w.Title))
                .OrderByDescending(w => WhatsAppWindowTitles.ScoreObservationWindow(w.ProcessName, w.Title))
                .ThenByDescending(w => w.IsActive)
                .FirstOrDefault();
            var available = connector?.IsAvailable == true;
            var evidence = CapabilityEvidenceEvaluator.ForDetect(available, window?.Title);
            return (evidence, available ? HarnessStepStatus.Pass : HarnessStepStatus.Fail, available ? null : "WhatsApp window not found", 0);
        });

        await AddStep("Read State", async () =>
        {
            if (connector is null)
                return (CapabilityEvidence.Fail(ConnectorCapabilities.Detect, "Connector not registered"), HarnessStepStatus.Fail, "Connector not registered", 0);
            var state = await connector.GetStateAsync(cancellationToken).ConfigureAwait(false);
            var evidence = CapabilityEvidenceEvaluator.ForDetect(state.IsConnected, state.Summary);
            return (evidence, state.IsConnected ? HarnessStepStatus.Pass : HarnessStepStatus.Fail, state.IsConnected ? null : state.Summary, 0);
        });

        var prereq = await _sandbox.CheckPrerequisitesAsync(cancellationToken).ConfigureAwait(false);
        var prereqEvidence = new CapabilityEvidence
        {
            Capability = ConnectorCapabilities.Detect,
            ClaimedSuccess = prereq.IsMet,
            ProvenSuccess = prereq.IsMet && prereq.InputVisible,
            EvidenceSummary = prereq.Message
        };
        var prereqStatus = prereq.IsMet ? HarnessStepStatus.Pass : HarnessStepStatus.PrerequisiteMissing;
        results.Add((BuildResult("Chat Prerequisites", runId, prereqEvidence, prereqStatus, prereq.Message, 0), prereqEvidence));

        await AddStep("Read Messages", async () =>
        {
            if (!prereq.IsMet)
                return (CapabilityEvidence.Fail(ConnectorCapabilities.Read, "No chat open"), HarnessStepStatus.PrerequisiteMissing, "No chat open", 0);
            var sandbox = await _sandbox.ReadMessagesAsync(cancellationToken).ConfigureAwait(false);
            var readContent = WhatsAppOperationTrace.Instance.LastReadContent ?? sandbox.Message;
            var readStrategy = sandbox.StrategyUsed ?? WhatsAppOperationTrace.Instance.LastReadStrategy;
            var evidence = CapabilityEvidenceEvaluator.ForRead(sandbox.Success, readContent, readStrategy);
            return (evidence, evidence.ProvenSuccess ? HarnessStepStatus.Pass : HarnessStepStatus.Fail, evidence.ProvenSuccess ? null : evidence.EvidenceSummary, sandbox.DurationMs);
        });

        await AddStep("Capture Fingerprint", async () =>
        {
            if (!prereq.IsMet)
                return (CapabilityEvidence.Fail(ConnectorCapabilities.Detect, "No chat open"), HarnessStepStatus.PrerequisiteMissing, "No chat open", 0);
            var sandbox = await _sandbox.CaptureFingerprintAsync(cancellationToken).ConfigureAwait(false);
            var evidence = CapabilityEvidenceEvaluator.ForFingerprint(sandbox.Success, WhatsAppOperationTrace.Instance.BeforeFingerprint);
            return (evidence, evidence.ProvenSuccess ? HarnessStepStatus.Pass : HarnessStepStatus.Fail, evidence.ProvenSuccess ? null : evidence.EvidenceSummary, sandbox.DurationMs);
        });

        await AddStep("Find Input Box", async () =>
        {
            if (!prereq.IsMet)
                return (CapabilityEvidence.Fail(ConnectorCapabilities.Input, "No chat open"), HarnessStepStatus.PrerequisiteMissing, "No chat open", 0);
            var sandbox = await _sandbox.FindInputAsync(cancellationToken).ConfigureAwait(false);
            var evidence = CapabilityEvidenceEvaluator.ForInput(sandbox.Success, sandbox.StrategyUsed, sandbox.SelectorUsed, WhatsAppOperationTrace.Instance.ComposeAreaFocused);
            return (evidence, evidence.ProvenSuccess ? HarnessStepStatus.Pass : HarnessStepStatus.Fail, evidence.ProvenSuccess ? null : evidence.EvidenceSummary, sandbox.DurationMs);
        });

        await AddStep("Insert Message", async () =>
        {
            if (!prereq.IsMet)
                return (CapabilityEvidence.Fail(ConnectorCapabilities.Write, "Open a chat first"), HarnessStepStatus.Fail, "Open a chat in WhatsApp first", 0);
            var sandbox = await _sandbox.InsertTextAsync(testMessage, cancellationToken).ConfigureAwait(false);
            var evidence = CapabilityEvidenceEvaluator.ForWrite(sandbox.Success, WhatsAppOperationTrace.Instance.UiaInsertConfirmed, WhatsAppOperationTrace.Instance.KeyboardInsertConfirmed, sandbox.StrategyUsed);
            return (evidence, evidence.ProvenSuccess ? HarnessStepStatus.Pass : HarnessStepStatus.Fail, evidence.ProvenSuccess ? null : evidence.EvidenceSummary, sandbox.DurationMs);
        });

        await AddStep("Send Message", async () =>
        {
            if (!sendApproved)
                return (new CapabilityEvidence { Capability = ConnectorCapabilities.Send, EvidenceSummary = "Skipped" }, HarnessStepStatus.Skipped, "Requires user-approved send", 0);
            var sandbox = await _sandbox.SendInsertedMessageAsync(cancellationToken).ConfigureAwait(false);
            var sendResult = new SendEvidenceResult
            {
                Success = sandbox.Success,
                Proven = sandbox.Success && WhatsAppOperationTrace.Instance.SendEvidenceComplete,
                ExecutionId = WhatsAppOperationTrace.Instance.ExecutionId ?? string.Empty,
                SendMethod = WhatsAppOperationTrace.Instance.SendMethod ?? sandbox.StrategyUsed ?? string.Empty,
                SendTimestampUtc = WhatsAppOperationTrace.Instance.LastSendUtc,
                ChatContext = WhatsAppOperationTrace.Instance.BeforeFingerprint?.ChatName ?? string.Empty,
                Message = sandbox.Message
            };
            var evidence = CapabilityEvidenceEvaluator.ForSend(sendResult);
            return (evidence, evidence.ProvenSuccess ? HarnessStepStatus.Pass : HarnessStepStatus.Fail, evidence.ProvenSuccess ? "Message sent" : evidence.EvidenceSummary, sandbox.DurationMs);
        });

        await AddStep("Verify Message", async () =>
        {
            var sandbox = await _sandbox.VerifyMessageAsync(testMessage, cancellationToken).ConfigureAwait(false);
            var verifyEvidence = WhatsAppOperationTrace.Instance.LastVerificationEvidence;
            var evidence = verifyEvidence is not null
                ? CapabilityEvidenceEvaluator.ForVerify(verifyEvidence)
                : CapabilityEvidence.Fail(ConnectorCapabilities.Verify, sandbox.Message);
            return (evidence, evidence.ProvenSuccess ? HarnessStepStatus.Pass : HarnessStepStatus.Fail, evidence.ProvenSuccess ? null : evidence.EvidenceSummary, sandbox.DurationMs);
        });

        await AddStep("Validate Fingerprint", async () =>
        {
            var sandbox = await _sandbox.ValidateFingerprintAsync(cancellationToken).ConfigureAwait(false);
            var evidence = CapabilityEvidenceEvaluator.ForFingerprintValidation(sandbox.Success, sandbox.Message);
            return (evidence, evidence.ProvenSuccess ? HarnessStepStatus.Pass : HarnessStepStatus.Fail, evidence.ProvenSuccess ? null : evidence.EvidenceSummary, sandbox.DurationMs);
        });

        await AddStep("Record Evidence", async () =>
        {
            var sandbox = await _sandbox.RecordEvidenceAsync(runId, cancellationToken).ConfigureAwait(false);
            var evidence = new CapabilityEvidence
            {
                Capability = ConnectorCapabilities.Verify,
                ClaimedSuccess = sandbox.Success,
                ProvenSuccess = sandbox.Success,
                EvidenceSummary = sandbox.Message
            };
            return (evidence, evidence.ProvenSuccess ? HarnessStepStatus.Pass : HarnessStepStatus.Fail, evidence.ProvenSuccess ? null : evidence.EvidenceSummary, sandbox.DurationMs);
        });

        return results;
    }

    private static ConnectorValidationRunResult BuildResult(
        string testName, string runId, CapabilityEvidence evidence, HarnessStepStatus status, string? reason, double ms) =>
        new()
        {
            ConnectorId = WinSparkConstants.WhatsAppConnectorId,
            TestName = testName,
            RunId = runId,
            Success = evidence.ProvenSuccess && status is HarnessStepStatus.Pass,
            ClaimedSuccess = evidence.ClaimedSuccess,
            ProvenSuccess = evidence.ProvenSuccess,
            Status = status,
            FailureReason = reason ?? (evidence.ProvenSuccess ? null : evidence.EvidenceSummary),
            EvidenceSummary = evidence.EvidenceSummary,
            ExecutionTimeMs = ms,
            SelectorUsed = WhatsAppOperationTrace.Instance.SelectorUsed,
            StrategyUsed = WhatsAppOperationTrace.Instance.SendMethod
                ?? WhatsAppOperationTrace.Instance.LastInputStrategy
                ?? WhatsAppOperationTrace.Instance.LastReadStrategy
                ?? WhatsAppOperationTrace.Instance.StrategyUsed
        };

    private static string MapTestToCapability(string testName) => testName switch
    {
        "Detect WhatsApp" or "Read State" or "Chat Prerequisites" or "Capture Fingerprint" or "Validate Fingerprint" => ConnectorCapabilities.Detect,
        "Read Messages" => ConnectorCapabilities.Read,
        "Find Input Box" => ConnectorCapabilities.Input,
        "Insert Message" => ConnectorCapabilities.Write,
        "Send Message" => ConnectorCapabilities.Send,
        "Verify Message" or "Record Evidence" => ConnectorCapabilities.Verify,
        _ => ConnectorCapabilities.Detect
    };
}
