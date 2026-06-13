using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage.Streams;
using WinSpark.Domain.Interfaces.Vision;
using WinSpark.Domain.Models.Vision;

namespace WinSpark.Infrastructure.Vision;

public sealed class WindowsOcrService : IOcrService
{
    private readonly IWindowVisualCaptureService _capture;

    public WindowsOcrService(IWindowVisualCaptureService capture)
    {
        _capture = capture;
    }

    public Task<OcrExtractionResult> ExtractTextAsync(byte[] imageBytes, CancellationToken cancellationToken = default) =>
        RecognizeAsync(imageBytes, cancellationToken);

    public Task<OcrExtractionResult> ExtractRegionsAsync(byte[] imageBytes, CancellationToken cancellationToken = default) =>
        RecognizeAsync(imageBytes, cancellationToken);

    public async Task<OcrExtractionResult> ExtractWindowAsync(long windowHandle, CancellationToken cancellationToken = default)
    {
        var capture = await _capture.CaptureWindowAsync(windowHandle, cancellationToken).ConfigureAwait(false);
        return await RecognizeAsync(capture.ImageBytes, cancellationToken).ConfigureAwait(false);
    }

    public async Task<OcrExtractionResult> ExtractAreaAsync(long windowHandle, CaptureRegion region, CancellationToken cancellationToken = default)
    {
        var capture = await _capture.CaptureRegionAsync(windowHandle, region, cancellationToken).ConfigureAwait(false);
        var cacheKey = OcrSnapshotCache.BuildKey(windowHandle, capture.Metadata.WindowWidth, capture.Metadata.WindowHeight, $"custom:{region.X},{region.Y}");
        return await RecognizeAsync(capture.ImageBytes, cancellationToken, cacheKey).ConfigureAwait(false);
    }

    private static async Task<OcrExtractionResult> RecognizeAsync(byte[] imageBytes, CancellationToken cancellationToken, string? cacheKey = null)
    {
        if (imageBytes.Length == 0)
            return new OcrExtractionResult { Success = false, ErrorMessage = "Empty image" };

        if (!string.IsNullOrWhiteSpace(cacheKey) && OcrSnapshotCache.TryGet(cacheKey, out var cached))
            return cached;

        try
        {
            var preprocessed = OcrImagePreprocessor.Preprocess(imageBytes);
            var engine = OcrEngine.TryCreateFromUserProfileLanguages();
            if (engine is null)
                return new OcrExtractionResult { Success = false, ErrorMessage = "Windows OCR engine unavailable" };

            using var stream = new InMemoryRandomAccessStream();
            await stream.WriteAsync(preprocessed.AsBuffer());
            stream.Seek(0);

            var decoder = await BitmapDecoder.CreateAsync(stream).AsTask(cancellationToken).ConfigureAwait(false);
            var softwareBitmap = await decoder.GetSoftwareBitmapAsync().AsTask(cancellationToken).ConfigureAwait(false);
            var ocrResult = await engine.RecognizeAsync(softwareBitmap).AsTask(cancellationToken).ConfigureAwait(false);

            var lines = new List<RecognizedTextLine>();
            var boxes = new List<TextBoundingBox>();
            foreach (var line in ocrResult.Lines)
            {
                var bounding = BuildLineBoundingBox(line);
                lines.Add(new RecognizedTextLine
                {
                    Text = line.Text,
                    Confidence = EstimateLineConfidence(line.Text),
                    BoundingBox = bounding
                });
                boxes.Add(bounding);
            }

            var text = ocrResult.Text ?? string.Empty;
            var confidence = lines.Count == 0 ? 0 : lines.Average(l => l.Confidence);

            var result = new OcrExtractionResult
            {
                Success = !string.IsNullOrWhiteSpace(text),
                Text = text,
                Confidence = confidence,
                Lines = lines,
                BoundingBoxes = boxes
            };

            if (!string.IsNullOrWhiteSpace(cacheKey))
                OcrSnapshotCache.Set(cacheKey, result);

            return result;
        }
        catch (Exception ex)
        {
            return new OcrExtractionResult { Success = false, ErrorMessage = ex.Message };
        }
    }

    /// <summary>
    /// Builds the bounding box that spans the WHOLE OCR line (union of every word rect).
    /// Windows OCR exposes per-word rects only; using just the first word's rect badly
    /// underestimates the line width and breaks left/right bubble classification and the
    /// same-row segment merge (which caused leading words to be dropped from messages).
    /// </summary>
    private static TextBoundingBox BuildLineBoundingBox(OcrLine line)
    {
        var words = line.Words;
        if (words is null || words.Count == 0)
            return new TextBoundingBox();

        double left = double.MaxValue, top = double.MaxValue, right = double.MinValue, bottom = double.MinValue;
        foreach (var word in words)
        {
            var box = word.BoundingRect;
            left = Math.Min(left, box.X);
            top = Math.Min(top, box.Y);
            right = Math.Max(right, box.X + box.Width);
            bottom = Math.Max(bottom, box.Y + box.Height);
        }

        return new TextBoundingBox
        {
            X = (int)left,
            Y = (int)top,
            Width = Math.Max(0, (int)(right - left)),
            Height = Math.Max(0, (int)(bottom - top))
        };
    }

    private static double EstimateLineConfidence(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return 0;
        var alpha = text.Count(char.IsLetterOrDigit);
        return Math.Clamp(alpha * 100.0 / text.Length, 40, 95);
    }
}
