using WinSpark.Domain.Interfaces.Connectors;
using WinSpark.Domain.Interfaces.Vision;
using WinSpark.Infrastructure.Vision;
using WinSpark.Domain.Models;
using WinSpark.Domain.Models.Connectors;
using WinSpark.Domain.Models.Vision;

namespace WinSpark.Infrastructure.Connectors.WhatsApp;

public sealed class MessageAppearanceDetector : IMessageAppearanceDetector
{
    private readonly IWindowVisualCaptureService _capture;
    private readonly IOcrService _ocr;
    private readonly IWhatsAppVisualLayoutService _layout;

    public MessageAppearanceDetector(
        IWindowVisualCaptureService capture,
        IOcrService ocr,
        IWhatsAppVisualLayoutService layout)
    {
        _capture = capture;
        _ocr = ocr;
        _layout = layout;
    }

    public async Task<MessageAppearanceResult> DetectAsync(WindowInfo window, string messageText, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(messageText))
            return new MessageAppearanceResult();

        var (w, h) = WindowCaptureNative.GetWindowSize(window.Handle);
        var layout = _layout.GetLayout(w, h);
        var region = _layout.GetRegion(w, h, "MessageArea");

        var capture = await _capture.CaptureRegionAsync(window.Handle, region, cancellationToken).ConfigureAwait(false);
        var ocr = await _ocr.ExtractTextAsync(capture.ImageBytes, cancellationToken).ConfigureAwait(false);
        _layout.RecordSuccessfulCapture(w, h, "MessageArea");

        var parsed = WhatsAppMessageParser.Parse(ocr.Text, ocr.Confidence);
        var normalized = Normalize(messageText);
        var matched = parsed.Messages.FirstOrDefault(m => Normalize(m).Contains(normalized, StringComparison.OrdinalIgnoreCase))
                      ?? (ocr.Text.Contains(messageText, StringComparison.OrdinalIgnoreCase) ? messageText : null);

        var appeared = !string.IsNullOrWhiteSpace(matched);
        var textMatchScore = appeared ? 70.0 : 0.0;
        var ocrScore = Math.Min(20, ocr.Confidence * 0.2);
        var regionScore = Math.Min(10, layout.OverallConfidence * 0.1);
        var confidence = Math.Clamp(textMatchScore + ocrScore + regionScore, 0, 100);

        return new MessageAppearanceResult
        {
            Appeared = appeared && confidence >= 55,
            Confidence = confidence,
            MatchedText = matched,
            OcrConfidence = ocr.Confidence,
            RegionConfidence = layout.OverallConfidence
        };
    }

    private static string Normalize(string text) =>
        text.Replace("\r", "").Replace("\n", " ").Trim();
}
