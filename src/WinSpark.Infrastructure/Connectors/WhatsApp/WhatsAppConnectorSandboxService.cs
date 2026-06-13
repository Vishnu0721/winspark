using System.Diagnostics;
using System.Text.Json;
using WinSpark.Domain.Constants;
using WinSpark.Domain.Entities;
using WinSpark.Domain.Interfaces.Automation;
using WinSpark.Domain.Interfaces.Connectors;
using WinSpark.Domain.Interfaces.Engines;
using WinSpark.Domain.Interfaces.Repositories;
using WinSpark.Domain.Interfaces.Services;
using WinSpark.Domain.Models.Connectors;

namespace WinSpark.Infrastructure.Connectors.WhatsApp;

public sealed class WhatsAppConnectorSandboxService : IWhatsAppConnectorSandbox
{
    private readonly IApplicationConnectorRegistry _connectorRegistry;
    private readonly IWindowDiscoveryEngine _discoveryEngine;
    private readonly IAutomationThreadManager _staManager;
    private readonly IWhatsAppReadStrategy _readStrategy;
    private readonly INotificationMonitorConnector _notificationMonitor;
    private readonly IWhatsAppSendAutomationService _sendAutomation;
    private readonly IChatFingerprintService _fingerprintService;
    private readonly IHybridVerificationService _hybridVerification;
    private readonly IAutomationTimelineService _timeline;
    private readonly IMessageTrackingRepository _messageTracking;

    public WhatsAppConnectorSandboxService(
        IApplicationConnectorRegistry connectorRegistry,
        IWindowDiscoveryEngine discoveryEngine,
        IAutomationThreadManager staManager,
        IWhatsAppReadStrategy readStrategy,
        INotificationMonitorConnector notificationMonitor,
        IWhatsAppSendAutomationService sendAutomation,
        IChatFingerprintService fingerprintService,
        IHybridVerificationService hybridVerification,
        IAutomationTimelineService timeline,
        IMessageTrackingRepository messageTracking)
    {
        _connectorRegistry = connectorRegistry;
        _discoveryEngine = discoveryEngine;
        _staManager = staManager;
        _readStrategy = readStrategy;
        _notificationMonitor = notificationMonitor;
        _sendAutomation = sendAutomation;
        _fingerprintService = fingerprintService;
        _hybridVerification = hybridVerification;
        _timeline = timeline;
        _messageTracking = messageTracking;
    }

    public async Task<ChatPrerequisiteResult> CheckPrerequisitesAsync(CancellationToken cancellationToken = default)
    {
        await _discoveryEngine.DiscoverAsync(cancellationToken).ConfigureAwait(false);
        var window = FindWhatsAppWindow();
        if (window is null)
            return new ChatPrerequisiteResult { Message = "WhatsApp is not running." };

        var ui = await _staManager.InvokeAsync(() => WhatsAppChatDetector.ProbeUi(window), cancellationToken).ConfigureAwait(false);
        return await WhatsAppChatDetector.EvaluateAsync(window, _readStrategy, _notificationMonitor, ui, cancellationToken).ConfigureAwait(false);
    }

    public Task<WhatsAppSandboxResult> ReadMessagesAsync(CancellationToken cancellationToken = default) =>
        RunAsync("read", async window =>
        {
            await RecordTimelineAsync(AutomationTimelineStage.Read, "Reading messages", cancellationToken).ConfigureAwait(false);
            var result = await _readStrategy.ReadMessagesAsync(window.Handle, cancellationToken).ConfigureAwait(false);
            WhatsAppOperationTrace.Instance.LastReadContent = result.Content;
            WhatsAppOperationTrace.Instance.LastReadStrategy = result.StrategyUsed;
            return (result.Success, result.Success ? Truncate(result.Content) : result.FailureReason ?? "Read failed", result.StrategyUsed, result.SelectorUsed);
        }, cancellationToken);

    public Task<WhatsAppSandboxResult> FindInputAsync(CancellationToken cancellationToken = default) =>
        RunAsync("input", async window =>
        {
            var result = await _readStrategy.FindInputAsync(window.Handle, cancellationToken).ConfigureAwait(false);
            var composeFocused = false;
            if (result.StrategyUsed == WhatsAppKeyboardAutomation.StrategyName)
            {
                composeFocused = await _staManager.InvokeAsync(
                    () => WhatsAppKeyboardAutomation.FocusComposeArea(window.Handle), cancellationToken).ConfigureAwait(false);
                WhatsAppOperationTrace.Instance.ComposeAreaFocused = composeFocused;
            }
            return (result.Success, result.Success ? "Input found" : result.FailureReason ?? "Input not found", result.StrategyUsed, result.SelectorUsed);
        }, cancellationToken);

    public Task<WhatsAppSandboxResult> CaptureFingerprintAsync(CancellationToken cancellationToken = default) =>
        RunAsync("fingerprint", async window =>
        {
            var fp = await _fingerprintService.CaptureAsync(window, cancellationToken).ConfigureAwait(false);
            WhatsAppOperationTrace.Instance.BeforeFingerprint = fp;
            await RecordTimelineAsync(AutomationTimelineStage.FingerprintCaptured, $"Chat={fp.ChatName}", cancellationToken).ConfigureAwait(false);
            var ok = !string.IsNullOrWhiteSpace(fp.ChatName) || !string.IsNullOrWhiteSpace(fp.LastMessage);
            return (ok, ok ? $"Fingerprint: {fp.ChatName}" : "Insufficient fingerprint data", null, null);
        }, cancellationToken);

    public Task<WhatsAppSandboxResult> InsertTextAsync(string text, CancellationToken cancellationToken = default) =>
        RunAsync("write", async window =>
        {
            var connector = _connectorRegistry.GetConnector(WinSparkConstants.WhatsAppConnectorId);
            if (connector is null)
                return (false, "Connector not registered", null, null);

            var send = await connector.SendContentAsync(new ConnectorSendRequest
            {
                Body = text,
                RequiresUserApproval = true
            }, cancellationToken).ConfigureAwait(false);

            if (send.Success && WhatsAppOperationTrace.Instance.StrategyUsed == WhatsAppKeyboardAutomation.StrategyName)
                WhatsAppOperationTrace.Instance.KeyboardInsertConfirmed = true;

            await RecordTimelineAsync(AutomationTimelineStage.MessageInserted, text, cancellationToken).ConfigureAwait(false);
            return (send.Success, send.Message, WhatsAppOperationTrace.Instance.StrategyUsed, WhatsAppOperationTrace.Instance.SelectorUsed);
        }, cancellationToken);

    public Task<WhatsAppSandboxResult> SendInsertedMessageAsync(CancellationToken cancellationToken = default) =>
        RunAsync("send", async window =>
        {
            var result = await _sendAutomation.SendInsertedMessageAsync(window, cancellationToken).ConfigureAwait(false);
            await RecordTimelineAsync(
                result.Proven ? AutomationTimelineStage.MessageSent : AutomationTimelineStage.VerificationFailed,
                result.Message, cancellationToken).ConfigureAwait(false);
            return (result.Success, result.Message, result.SendMethod, null);
        }, cancellationToken);

    public Task<WhatsAppSandboxResult> VerifyMessageAsync(string text, CancellationToken cancellationToken = default) =>
        RunAsync("verify", async window =>
        {
            await RecordTimelineAsync(AutomationTimelineStage.VerificationStarted, text, cancellationToken).ConfigureAwait(false);
            WhatsAppOperationTrace.Instance.LastInsertedText = text;

            var connector = _connectorRegistry.GetConnector(WinSparkConstants.WhatsAppConnectorId);
            if (connector is not null)
                await connector.VerifyActionAsync("sandbox", cancellationToken).ConfigureAwait(false);

            var hybrid = await _hybridVerification.VerifyAsync(
                window, text, WhatsAppOperationTrace.Instance.BeforeFingerprint, cancellationToken).ConfigureAwait(false);
            var evidence = hybrid.Evidence;
            var proven = hybrid.Verified;

            await RecordTimelineAsync(
                proven ? AutomationTimelineStage.VerificationPassed : AutomationTimelineStage.VerificationFailed,
                evidence?.Summary ?? hybrid.Reasoning, cancellationToken).ConfigureAwait(false);

            var sourceLine = string.Join(", ", hybrid.EvidenceSources);
            return (proven, $"{hybrid.Reasoning} [{sourceLine}] ({hybrid.Confidence}/100)", null, null);
        }, cancellationToken);

    public Task<WhatsAppSandboxResult> ValidateFingerprintAsync(CancellationToken cancellationToken = default) =>
        RunAsync("fingerprint-validate", async window =>
        {
            var before = WhatsAppOperationTrace.Instance.BeforeFingerprint;
            var after = WhatsAppOperationTrace.Instance.AfterFingerprint ?? await _fingerprintService.CaptureAsync(window, cancellationToken).ConfigureAwait(false);
            if (before is null)
                return (false, "No before fingerprint captured", null, null);

            var (valid, reason) = _fingerprintService.Validate(before, after);
            return (valid, reason, null, null);
        }, cancellationToken);

    public Task<WhatsAppSandboxResult> RecordEvidenceAsync(string runId, CancellationToken cancellationToken = default) =>
        RunAsync("record", async window =>
        {
            var evidence = WhatsAppOperationTrace.Instance.LastVerificationEvidence;
            var sendProven = WhatsAppOperationTrace.Instance.SendTriggered && WhatsAppOperationTrace.Instance.LastSendUtc.HasValue;
            var verifyProven = evidence?.PassesThreshold ?? false;

            var record = new MessageTrackingEntity
            {
                ExecutionId = WhatsAppOperationTrace.Instance.ExecutionId ?? Guid.NewGuid().ToString("N"),
                RunId = runId,
                MessageText = WhatsAppOperationTrace.Instance.LastInsertedText ?? string.Empty,
                ChatFingerprintJson = JsonSerializer.Serialize(WhatsAppOperationTrace.Instance.BeforeFingerprint),
                SendMethod = WhatsAppOperationTrace.Instance.SendMethod ?? WhatsAppOperationTrace.Instance.StrategyUsed ?? string.Empty,
                SentUtc = WhatsAppOperationTrace.Instance.LastSendUtc,
                VerifiedUtc = verifyProven ? DateTime.UtcNow : null,
                VerificationConfidence = evidence?.ConfidenceScore ?? 0,
                ProvenSend = sendProven,
                ProvenVerify = verifyProven,
                EvidenceJson = JsonSerializer.Serialize(evidence)
            };

            await _messageTracking.InsertAsync(record, cancellationToken).ConfigureAwait(false);
            var ok = sendProven || verifyProven;
            return (ok, $"Evidence recorded — send={sendProven}, verify={verifyProven}", null, null);
        }, cancellationToken);

    private async Task RecordTimelineAsync(string stage, string summary, CancellationToken cancellationToken)
    {
        await _timeline.RecordAsync(stage, summary, WhatsAppOperationTrace.Instance.ExecutionId, detailsJson: null, cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    private async Task<WhatsAppSandboxResult> RunAsync(
        string operation,
        Func<Domain.Models.WindowInfo, Task<(bool ok, string msg, string? strategy, string? selector)>> action,
        CancellationToken cancellationToken)
    {
        var sw = Stopwatch.StartNew();
        try
        {
            await _discoveryEngine.DiscoverAsync(cancellationToken).ConfigureAwait(false);
            var window = FindWhatsAppWindow();
            if (window is null)
            {
                return new WhatsAppSandboxResult
                {
                    Success = false,
                    Operation = operation,
                    Message = "WhatsApp window not found — open WhatsApp Desktop first.",
                    DurationMs = sw.Elapsed.TotalMilliseconds
                };
            }

            var (ok, msg, strategy, selector) = await action(window).ConfigureAwait(false);
            sw.Stop();
            return new WhatsAppSandboxResult
            {
                Success = ok,
                Operation = operation,
                Message = msg,
                StrategyUsed = strategy,
                SelectorUsed = selector,
                DurationMs = sw.Elapsed.TotalMilliseconds
            };
        }
        catch (Exception ex)
        {
            sw.Stop();
            return new WhatsAppSandboxResult
            {
                Success = false,
                Operation = operation,
                Message = ex.Message,
                DurationMs = sw.Elapsed.TotalMilliseconds
            };
        }
    }

    private static string Truncate(string? text) =>
        string.IsNullOrEmpty(text) ? "OK" : text.Length <= 120 ? text : text[..120] + "…";

    private Domain.Models.WindowInfo? FindWhatsAppWindow()
    {
        var snapshot = _discoveryEngine.CurrentSnapshot;
        if (snapshot is null)
            return null;

        return snapshot.Windows.FirstOrDefault(w => w.IsActive &&
                   w.ProcessName.Contains("WhatsApp", StringComparison.OrdinalIgnoreCase))
               ?? snapshot.Windows.FirstOrDefault(w =>
                   w.ProcessName.Contains("WhatsApp", StringComparison.OrdinalIgnoreCase))
               ?? snapshot.Windows.FirstOrDefault(w =>
                   w.Title.Contains("WhatsApp", StringComparison.OrdinalIgnoreCase));
    }
}
