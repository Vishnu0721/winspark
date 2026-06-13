using WinSpark.Domain.Models.AI;
using WinSpark.Domain.Models.Vision;
using WinSpark.Domain.Utilities;

namespace WinSpark.Infrastructure.Services.WhatsApp;

internal static class WhatsAppOcrDisplayTimeExtractor
{
    public static string? ExtractDisplayTimeForMessage(
        OcrExtractionResult? ocr,
        string messageText,
        int regionWidth)
    {
        if (ocr is null || ocr.Lines.Count == 0 || string.IsNullOrWhiteSpace(messageText))
            return null;

        var target = WhatsAppOcrQualityHelper.CleanMessageText(messageText);
        if (string.IsNullOrWhiteSpace(target))
            return null;

        var width = regionWidth > 0
            ? regionWidth
            : ocr.Lines.Max(l => l.BoundingBox.X + l.BoundingBox.Width);

        var bubbles = WhatsAppOcrTextNormalizer.GroupBubblesForDiagnostics(ocr.Lines, width);
        var timestampLines = ocr.Lines
            .Where(l => !string.IsNullOrWhiteSpace(l.Text))
            .Where(l => WhatsAppOcrQualityHelper.IsTimestampOnly(l.Text.Trim()))
            .OrderBy(l => l.BoundingBox.Y)
            .ToList();

        for (var i = bubbles.Count - 1; i >= 0; i--)
        {
            var bubble = bubbles[i];
            var bubbleText = WhatsAppOcrQualityHelper.CleanMessageText(bubble.Text);
            if (string.IsNullOrWhiteSpace(bubbleText))
                continue;

            if (!ContainsMessageText(bubbleText, target))
                continue;

            return FindNearestTimestamp(timestampLines, bubble.BottomY);
        }

        return null;
    }

    public static string? ExtractLatestOutgoingDisplayTime(
        OcrExtractionResult? ocr,
        IReadOnlyList<WhatsAppMessage> orderedThread,
        int regionWidth)
    {
        for (var i = orderedThread.Count - 1; i >= 0; i--)
        {
            if (orderedThread[i].Sender != MessageSender.Us)
                continue;

            var text = WhatsAppOcrQualityHelper.CleanMessageText(orderedThread[i].Text);
            if (string.IsNullOrWhiteSpace(text))
                continue;

            return ExtractDisplayTimeForMessage(ocr, text, regionWidth);
        }

        return null;
    }

    private static bool ContainsMessageText(string bubbleText, string target) =>
        bubbleText.Contains(target, StringComparison.OrdinalIgnoreCase) ||
        target.Contains(bubbleText, StringComparison.OrdinalIgnoreCase);

    private static string? FindNearestTimestamp(IReadOnlyList<RecognizedTextLine> timestampLines, int bubbleBottomY)
    {
        RecognizedTextLine? best = null;
        var bestDistance = int.MaxValue;

        foreach (var line in timestampLines)
        {
            var y = line.BoundingBox.Y;
            if (y < bubbleBottomY - 6)
                continue;

            var distance = Math.Abs(y - bubbleBottomY);
            if (distance > 24)
                continue;

            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = line;
            }
        }

        return best is null ? null : best.Text.Trim();
    }
}
