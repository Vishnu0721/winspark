using WinSpark.Domain.Interfaces.Connectors;
using WinSpark.Domain.Interfaces.Vision;
using WinSpark.Domain.Models;
using WinSpark.Domain.Models.Connectors;
using WinSpark.Domain.Models.Vision;
using WinSpark.Domain.Utilities;
using WinSpark.Infrastructure.Vision;

namespace WinSpark.Infrastructure.Connectors.WhatsApp;

public sealed class MessageAppearanceDetector : IMessageAppearanceDetector
{
    private static readonly string[] RegionPriority = ["MessageAreaRecent", "MessageArea"];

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

        MessageAppearanceResult? best = null;
        var (w, h) = WindowCaptureNative.GetWindowSize(window.Handle);
        var layout = _layout.GetLayout(w, h);

        foreach (var regionName in RegionPriority)
        {
            var region = _layout.GetRegion(w, h, regionName);
            var capture = await _capture.CaptureRegionAsync(window.Handle, region, cancellationToken).ConfigureAwait(false);
            var ocr = await _ocr.ExtractTextAsync(capture.ImageBytes, cancellationToken).ConfigureAwait(false);
            _layout.RecordSuccessfulCapture(w, h, regionName);

            var regionConfidence = layout.Regions.TryGetValue(regionName, out var layoutRegion)
                ? layoutRegion.Confidence
                : layout.OverallConfidence;

            var scored = ScoreMatch(messageText, ocr.Text, ocr.Confidence, regionConfidence, regionName);
            if (scored.Appeared)
                return scored;

            if (best is null || scored.Confidence > best.Confidence)
                best = scored;
        }

        return best ?? new MessageAppearanceResult();
    }

    internal static MessageAppearanceResult ScoreMatch(
        string messageText,
        string ocrText,
        double ocrConfidence,
        double regionConfidence,
        string regionName = "MessageArea")
    {
        var normalized = Normalize(messageText);
        var parsed = WhatsAppMessageParser.Parse(ocrText, ocrConfidence);
        var matched = parsed.Messages.FirstOrDefault(m => Normalize(m).Contains(normalized, StringComparison.OrdinalIgnoreCase))
                      ?? (ocrText.Contains(messageText, StringComparison.OrdinalIgnoreCase) ? messageText : null);

        var fuzzyMatch = string.IsNullOrWhiteSpace(matched) &&
                         WhatsAppOcrQualityHelper.DraftTextPresent(ocrText, messageText);
        var appeared = !string.IsNullOrWhiteSpace(matched) || fuzzyMatch;

        var textMatchScore = matched is not null ? 70.0 : fuzzyMatch ? 58.0 : 0.0;
        var ocrScore = Math.Min(20, ocrConfidence * 0.2);
        var regionScore = Math.Min(10, regionConfidence * 0.1);
        var confidence = Math.Clamp(textMatchScore + ocrScore + regionScore, 0, 100);
        var minConfidence = fuzzyMatch && matched is null ? 42 : 48;

        return new MessageAppearanceResult
        {
            Appeared = appeared && confidence >= minConfidence,
            Confidence = confidence,
            MatchedText = matched ?? (fuzzyMatch ? messageText : null),
            OcrConfidence = ocrConfidence,
            RegionConfidence = regionConfidence
        };
    }

    private static string Normalize(string text) =>
        text.Replace("\r", "").Replace("\n", " ").Trim();
}
