using System.Text.RegularExpressions;
using WinSpark.Domain.Interfaces.AI;
using WinSpark.Domain.Interfaces.Connectors;
using WinSpark.Domain.Interfaces.Vision;
using WinSpark.Domain.Models;
using WinSpark.Domain.Models.Connectors;
using WinSpark.Domain.Models.Vision;

namespace WinSpark.Infrastructure.Connectors.WhatsApp;

public sealed class UnreadBadgeDetector : IUnreadBadgeDetector
{
    private const double GptEscalationThreshold = 60;

    private readonly IWindowVisualCaptureService _capture;
    private readonly IOcrService _ocr;
    private readonly IVisualIntelligenceService _visualIntelligence;

    public UnreadBadgeDetector(
        IWindowVisualCaptureService capture,
        IOcrService ocr,
        IVisualIntelligenceService visualIntelligence)
    {
        _capture = capture;
        _ocr = ocr;
        _visualIntelligence = visualIntelligence;
    }

    public async Task<UnreadBadgeDetectionResult> DetectAsync(WindowInfo window, CancellationToken cancellationToken = default)
    {
        var sidebar = await _capture.CaptureAreaAsync(window.Handle, WindowCaptureArea.Sidebar, cancellationToken).ConfigureAwait(false);
        var ocr = await _ocr.ExtractTextAsync(sidebar.ImageBytes, cancellationToken).ConfigureAwait(false);
        var count = ExtractUnreadCount(ocr.Text);
        var confidence = ocr.Confidence;

        if (confidence < GptEscalationThreshold && count == 0)
        {
            var improved = await _visualIntelligence.InterpretLowConfidenceAsync(
                ocr.Text, window.Title, null, confidence, cancellationToken).ConfigureAwait(false);
            if (improved is not null)
            {
                count = ExtractUnreadCount(improved.RawOcrText);
                confidence = Math.Max(confidence, improved.Confidence);
            }
        }

        return new UnreadBadgeDetectionResult
        {
            UnreadCount = count,
            UnreadConfidence = confidence,
            Source = "OCR",
            RawText = ocr.Text
        };
    }

    internal static int ExtractUnreadCount(string text)
    {
        var matches = Regex.Matches(text, @"\b(\d{1,3})\b");
        var counts = matches.Select(m => int.TryParse(m.Groups[1].Value, out var n) ? n : 0)
            .Where(n => n > 0 && n <= 999)
            .ToList();
        return counts.Count == 0 ? 0 : counts.Max();
    }
}
