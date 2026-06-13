using WinSpark.Domain.Interfaces.Automation;
using WinSpark.Domain.Interfaces.Connectors;
using WinSpark.Domain.Models;
using WinSpark.Domain.Models.Connectors;

namespace WinSpark.Infrastructure.Connectors.WhatsApp;

public sealed class WhatsAppSendAutomationService : IWhatsAppSendAutomationService
{
    private readonly IAutomationThreadManager _staManager;
    private readonly IChatFingerprintService _fingerprintService;

    public WhatsAppSendAutomationService(
        IAutomationThreadManager staManager,
        IChatFingerprintService fingerprintService)
    {
        _staManager = staManager;
        _fingerprintService = fingerprintService;
    }

    public async Task<SendEvidenceResult> SendInsertedMessageAsync(WindowInfo window, CancellationToken cancellationToken = default)
    {
        var executionId = Guid.NewGuid().ToString("N");
        WhatsAppOperationTrace.Instance.ExecutionId = executionId;

        var text = WhatsAppOperationTrace.Instance.LastInsertedText;
        if (string.IsNullOrWhiteSpace(text))
        {
            return new SendEvidenceResult
            {
                Success = false,
                Proven = false,
                ExecutionId = executionId,
                Message = "No text to send — insert message first"
            };
        }

        // Preserve insert/input strategy — fingerprint capture runs read/OCR and must not override send path.
        var useKeyboard = WhatsAppOperationTrace.Instance.KeyboardInsertConfirmed ||
            WhatsAppOperationTrace.Instance.LastInputStrategy == WhatsAppKeyboardAutomation.StrategyName;

        if (WhatsAppOperationTrace.Instance.BeforeFingerprint is null)
        {
            var fingerprint = await _fingerprintService.CaptureAsync(window, cancellationToken).ConfigureAwait(false);
            WhatsAppOperationTrace.Instance.BeforeFingerprint = fingerprint;
        }

        var sent = await _staManager.InvokeAsync(() =>
        {
            if (!WhatsAppKeyboardAutomation.FocusWindow(window.Handle))
                return false;

            if (useKeyboard)
                return WhatsAppKeyboardAutomation.SendMessage(window.Handle);

            if (!WhatsAppKeyboardAutomation.FocusWindow(window.Handle))
                return false;

            var root = System.Windows.Automation.AutomationElement.FromHandle(new IntPtr(window.Handle));
            if (root is null)
                return false;

            var ok = WhatsAppUiAutomation.InvokeSend(root);
            if (ok)
            {
                WhatsAppOperationTrace.Instance.SendTriggered = true;
                WhatsAppOperationTrace.Instance.LastSendUtc = DateTime.UtcNow;
                WhatsAppOperationTrace.Instance.SendMethod = "UiaInvokeSend";
                WhatsAppOperationTrace.Instance.SendEvidenceComplete = true;
            }

            return ok;
        }, cancellationToken).ConfigureAwait(false);

        var sendUtc = WhatsAppOperationTrace.Instance.LastSendUtc;
        var proven = useKeyboard
            ? WhatsAppOperationTrace.Instance.SendEvidenceComplete && WhatsAppOperationTrace.Instance.SendTriggered
            : sent && sendUtc.HasValue && WhatsAppOperationTrace.Instance.SendEvidenceComplete;

        return new SendEvidenceResult
        {
            Success = sent,
            Proven = proven,
            ExecutionId = executionId,
            SendMethod = WhatsAppOperationTrace.Instance.SendMethod ?? (useKeyboard ? "KeyboardEnter" : "UiaInvokeSend"),
            SendTimestampUtc = sendUtc,
            ChatContext = WhatsAppOperationTrace.Instance.BeforeFingerprint?.ChatName ?? string.Empty,
            Fingerprint = WhatsAppOperationTrace.Instance.BeforeFingerprint,
            Message = proven
                ? $"Send proven via {WhatsAppOperationTrace.Instance.SendMethod} at {sendUtc:O}"
                : sent ? "Send claimed but evidence incomplete" : "Send failed"
        };
    }
}
