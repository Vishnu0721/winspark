using WinSpark.Domain.Models;
using WinSpark.Domain.Models.Connectors;

namespace WinSpark.Domain.Interfaces.Connectors;

public interface IChatFingerprintService
{
    Task<ChatFingerprint> CaptureAsync(WindowInfo window, CancellationToken cancellationToken = default);
    (bool Valid, string Reason) Validate(ChatFingerprint before, ChatFingerprint after);
}

public interface IWhatsAppSendAutomationService
{
    Task<SendEvidenceResult> SendInsertedMessageAsync(WindowInfo window, CancellationToken cancellationToken = default);
}

public interface IVerificationEvidenceEngine
{
    VerificationEvidence Evaluate(
        string messageText,
        ChatFingerprint? beforeFingerprint,
        ChatFingerprint? afterFingerprint,
        bool messageVisible,
        bool notificationReceived,
        DateTime? sendTimestampUtc,
        bool manualConfirmation = false,
        OcrVerificationSignals? ocr = null);
}
