using WinSpark.Domain.Interfaces.AI;
using WinSpark.Domain.Interfaces.Connectors;
using WinSpark.Domain.Models;
using WinSpark.Domain.Models.Connectors;

namespace WinSpark.Infrastructure.Connectors.WhatsApp;

public sealed class HybridVerificationService : IHybridVerificationService
{
    private const double GptEscalationThreshold = 60;

    private readonly IWhatsAppOcrReader _ocrReader;
    private readonly IVerificationEvidenceEngine _evidenceEngine;
    private readonly INotificationMonitorConnector _notificationMonitor;
    private readonly IVisualIntelligenceService _visualIntelligence;
    private readonly IChatFingerprintService _fingerprintService;
    private readonly IMessageAppearanceDetector _appearanceDetector;

    public HybridVerificationService(
        IWhatsAppOcrReader ocrReader,
        IVerificationEvidenceEngine evidenceEngine,
        INotificationMonitorConnector notificationMonitor,
        IVisualIntelligenceService visualIntelligence,
        IChatFingerprintService fingerprintService,
        IMessageAppearanceDetector appearanceDetector)
    {
        _ocrReader = ocrReader;
        _evidenceEngine = evidenceEngine;
        _notificationMonitor = notificationMonitor;
        _visualIntelligence = visualIntelligence;
        _fingerprintService = fingerprintService;
        _appearanceDetector = appearanceDetector;
    }

    public async Task<VerificationResult> VerifyAsync(
        WindowInfo window,
        string messageText,
        ChatFingerprint? beforeFingerprint,
        CancellationToken cancellationToken = default)
    {
        var sources = new List<string>();
        var scores = new Dictionary<string, int>();

        // 1. UIA
        var uiaVisible = WhatsAppOperationTrace.Instance.MessageVisibleInChat;
        if (uiaVisible)
        {
            sources.Add("UIA");
            scores["UIA"] = 20;
        }

        // 2. Keyboard evidence
        var keyboardEvidence = WhatsAppOperationTrace.Instance.SendEvidenceComplete &&
                               WhatsAppOperationTrace.Instance.SendTriggered;
        if (keyboardEvidence)
        {
            sources.Add("Keyboard");
            scores["Keyboard"] = 20;
        }

        // 3. OCR message match — primary visual appearance in chat region
        var appearance = await _appearanceDetector.DetectAsync(window, messageText, cancellationToken).ConfigureAwait(false);
        WhatsAppOperationTrace.Instance.MessageAppearanceVisible = appearance.Appeared;
        WhatsAppOperationTrace.Instance.MessageVisibleInChat = appearance.Appeared || uiaVisible;
        WhatsAppOperationTrace.Instance.LastOcrConfidence = appearance.OcrConfidence;
        WhatsAppOperationTrace.Instance.LastRegionConfidence = appearance.RegionConfidence;

        if (appearance.Appeared)
        {
            sources.Add("MessageAppearance");
            scores["MessageAppearance"] = 35;
        }

        var ocrContext = await _ocrReader.ReadConversationAsync(window, cancellationToken).ConfigureAwait(false);
        sources.Add("OCR");

        if (ocrContext.Confidence < GptEscalationThreshold)
        {
            var notifications = await _notificationMonitor.GetWhatsAppNotificationsAsync(3, cancellationToken).ConfigureAwait(false);
            var notifyContext = notifications.FirstOrDefault()?.Preview;
            var improved = await _visualIntelligence.InterpretLowConfidenceAsync(
                ocrContext.RawOcrText, window.Title, notifyContext, ocrContext.Confidence, cancellationToken).ConfigureAwait(false);
            if (improved is not null)
            {
                ocrContext = improved;
                sources.Add("GPT-5.5");
            }
        }

        var ocrMessageVisible = appearance.Appeared ||
            (!string.IsNullOrWhiteSpace(messageText) &&
             (ocrContext.VisibleMessages.Any(m => m.Contains(messageText, StringComparison.OrdinalIgnoreCase)) ||
              ocrContext.RawOcrText.Contains(messageText, StringComparison.OrdinalIgnoreCase)));

        if (ocrMessageVisible && !appearance.Appeared)
            scores["OCRMessage"] = 25;

        // 4. Notification match
        var notificationsPresent = (await _notificationMonitor.GetWhatsAppNotificationsAsync(3, cancellationToken).ConfigureAwait(false)).Count > 0;
        if (notificationsPresent)
        {
            sources.Add("Notification");
            scores["Notification"] = 15;
        }

        // 5. Manual confirmation
        if (WhatsAppOperationTrace.Instance.ManualVerificationConfirmed)
        {
            sources.Add("Manual");
            scores["Manual"] = 20;
        }

        var afterFingerprint = await _fingerprintService.CaptureAsync(window, cancellationToken).ConfigureAwait(false);
        WhatsAppOperationTrace.Instance.AfterFingerprint = afterFingerprint;

        var ocrChatMatch = !string.IsNullOrWhiteSpace(beforeFingerprint?.ChatName) &&
                           !string.IsNullOrWhiteSpace(ocrContext.ChatName) &&
                           beforeFingerprint.ChatName.Equals(ocrContext.ChatName, StringComparison.OrdinalIgnoreCase);

        var hybridConfidence = Math.Min(100, scores.Values.Sum());
        WhatsAppOperationTrace.Instance.LastVerifyConfidence = hybridConfidence;

        var ocrSignals = new OcrVerificationSignals
        {
            OcrMessageVisible = ocrMessageVisible,
            OcrChatMatch = ocrChatMatch,
            OcrTimestampMatch = ocrContext.Timestamps.Count > 0,
            OcrContextMatch = !string.IsNullOrWhiteSpace(ocrContext.ChatName) && ocrContext.VisibleMessages.Count > 0,
            MessageAppearanceVisible = appearance.Appeared,
            OcrConfidence = ocrContext.Confidence,
            RegionConfidence = appearance.RegionConfidence,
            MessageAppearanceConfidence = appearance.Confidence,
            HybridConfidence = hybridConfidence
        };

        var evidence = _evidenceEngine.Evaluate(
            messageText,
            beforeFingerprint,
            afterFingerprint,
            uiaVisible || appearance.Appeared,
            notificationsPresent,
            WhatsAppOperationTrace.Instance.LastSendUtc,
            WhatsAppOperationTrace.Instance.ManualVerificationConfirmed,
            ocrSignals);

        WhatsAppOperationTrace.Instance.LastVerificationEvidence = evidence;
        WhatsAppOperationTrace.Instance.LastOcrContext = ocrContext;

        var matched = appearance.MatchedText ??
            ocrContext.VisibleMessages.FirstOrDefault(m => m.Contains(messageText, StringComparison.OrdinalIgnoreCase));

        return new VerificationResult
        {
            Verified = evidence.PassesThreshold,
            Confidence = evidence.ConfidenceScore,
            EvidenceSources = sources.Distinct().ToList(),
            Reasoning = evidence.Summary,
            MatchedMessage = matched ?? (ocrMessageVisible ? messageText : null),
            Evidence = evidence
        };
    }
}
