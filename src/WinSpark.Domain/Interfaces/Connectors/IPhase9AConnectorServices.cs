using WinSpark.Domain.Models;
using WinSpark.Domain.Models.Connectors;
using WinSpark.Domain.Models.Vision;

namespace WinSpark.Domain.Interfaces.Connectors;

public interface IWhatsAppOcrReader
{
    Task<WhatsAppConversationContext> ReadConversationAsync(WindowInfo window, CancellationToken cancellationToken = default);
    Task<WhatsAppConversationContext> ReadFromCaptureAsync(WindowCapture window, CancellationToken cancellationToken = default);
}

public interface IVisualChatDetector
{
    Task<VisualChatDetectionResult> DetectAsync(WindowInfo window, CancellationToken cancellationToken = default);
}

public interface IUnreadBadgeDetector
{
    Task<UnreadBadgeDetectionResult> DetectAsync(WindowInfo window, CancellationToken cancellationToken = default);
}

public interface IHybridVerificationService
{
    Task<VerificationResult> VerifyAsync(
        WindowInfo window,
        string messageText,
        ChatFingerprint? beforeFingerprint,
        CancellationToken cancellationToken = default);
}

public interface IOcrDiagnosticsService
{
    Task<OcrDiagnosticsResult> CaptureAsync(long windowHandle, CancellationToken cancellationToken = default);
    Task<OcrDiagnosticsResult> RunOcrAsync(long windowHandle, CancellationToken cancellationToken = default);
    Task<string> SaveSnapshotAsync(byte[] imageBytes, string recognizedText, CancellationToken cancellationToken = default);
}

public interface IWhatsAppVisualLayoutService
{
    WhatsAppVisualLayout GetLayout(int windowWidth, int windowHeight);
    CaptureRegion GetRegion(int windowWidth, int windowHeight, string regionName);
    void RecordSuccessfulCapture(int windowWidth, int windowHeight, string regionName);
}

public interface IVisualFingerprintService
{
    Task<VisualFingerprint> CaptureAsync(WindowInfo window, CancellationToken cancellationToken = default);
    (bool Match, double Confidence, string Reason) ValidateFuzzy(VisualFingerprint before, VisualFingerprint after);
}

public interface IMessageAppearanceDetector
{
    Task<MessageAppearanceResult> DetectAsync(WindowInfo window, string messageText, CancellationToken cancellationToken = default);
}
