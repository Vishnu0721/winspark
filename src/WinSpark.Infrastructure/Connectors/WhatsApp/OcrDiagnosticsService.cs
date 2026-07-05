using WinSpark.Domain.Interfaces.Connectors;
using WinSpark.Domain.Interfaces.Vision;
using WinSpark.Domain.Models.Connectors;
using WinSpark.Infrastructure.Connectors.WhatsApp;
using WinSpark.Infrastructure.Services.WhatsApp;

namespace WinSpark.Infrastructure.Connectors.WhatsApp;

public sealed class OcrDiagnosticsService : IOcrDiagnosticsService
{
    private readonly IWindowVisualCaptureService _capture;
    private readonly IWhatsAppOcrReader _ocrReader;

    public OcrDiagnosticsService(
        IWindowVisualCaptureService capture,
        IWhatsAppOcrReader ocrReader)
    {
        _capture = capture;
        _ocrReader = ocrReader;
    }

    public async Task<OcrDiagnosticsResult> CaptureAsync(long windowHandle, CancellationToken cancellationToken = default)
    {
        windowHandle = WhatsAppCaptureHandleResolver.Resolve(windowHandle);
        if (windowHandle <= 0)
            return new OcrDiagnosticsResult { Success = false, Message = "WhatsApp window not found" };

        // WebView2 content is blank via PrintWindow — must screen-capture after brief foreground.
        var boundsHandle = WhatsAppCaptureHandleResolver.ResolveCaptureBoundsHandle(windowHandle);
        if (boundsHandle <= 0)
            boundsHandle = windowHandle;

        await WhatsAppForegroundHelper.EnsureWhatsAppForegroundAsync(boundsHandle, cancellationToken, maxAttempts: 4, settleDelayMs: 200)
            .ConfigureAwait(false);
        await Task.Delay(300, cancellationToken).ConfigureAwait(false);

        var (imageBytes, _) = await WhatsAppSidebarCaptureHelper
            .CaptureFullWindowScreenAsync(_capture, boundsHandle, cancellationToken)
            .ConfigureAwait(false);

        if (imageBytes.Length == 0)
            return new OcrDiagnosticsResult { Success = false, Message = "Screen capture failed — bring WhatsApp to foreground and try again" };

        return new OcrDiagnosticsResult
        {
            Success = true,
            Message = $"Screen-captured {imageBytes.Length} bytes at {DateTime.UtcNow:O}",
            ImageBytes = imageBytes
        };
    }

    public async Task<OcrDiagnosticsResult> RunOcrAsync(long windowHandle, CancellationToken cancellationToken = default)
    {
        var capture = await CaptureAsync(windowHandle, cancellationToken).ConfigureAwait(false);
        if (!capture.Success || capture.ImageBytes is null)
            return capture;

        windowHandle = WhatsAppCaptureHandleResolver.Resolve(windowHandle);
        var window = new Domain.Models.WindowInfo { Handle = windowHandle };
        var context = await _ocrReader.ReadConversationAsync(window, cancellationToken).ConfigureAwait(false);
        var success = !string.IsNullOrWhiteSpace(context.RawOcrText);

        return new OcrDiagnosticsResult
        {
            Success = success,
            Message = success ? "OCR complete" : "OCR returned no text — ensure a chat is open and visible",
            ImageBytes = capture.ImageBytes,
            RecognizedText = context.RawOcrText,
            Confidence = context.Confidence,
            DetectedChatName = context.ChatName,
            DetectedMessages = context.VisibleMessages
        };
    }

    public async Task<string> SaveSnapshotAsync(byte[] imageBytes, string recognizedText, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "WinSpark", "OcrSnapshots");
        Directory.CreateDirectory(dir);
        var id = Guid.NewGuid().ToString("N");
        var imagePath = Path.Combine(dir, $"{id}.png");
        var textPath = Path.Combine(dir, $"{id}.txt");
        await File.WriteAllBytesAsync(imagePath, imageBytes, cancellationToken).ConfigureAwait(false);
        await File.WriteAllTextAsync(textPath, recognizedText, cancellationToken).ConfigureAwait(false);
        return imagePath;
    }
}
