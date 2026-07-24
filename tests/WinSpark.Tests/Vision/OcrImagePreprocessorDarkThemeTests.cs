using System.Drawing;
using System.Drawing.Imaging;
using WinSpark.Infrastructure.Vision;

namespace WinSpark.Tests.Vision;

/// <summary>
/// Dark-aware OCR preprocess — improves WhatsApp dark theme without changing matchers.
/// </summary>
public sealed class OcrImagePreprocessorDarkThemeTests
{
    [Fact]
    public void IsLikelyDarkBackground_TrueForDarkChrome()
    {
        var bytes = CreateSolidPng(80, 40, Color.FromArgb(32, 32, 32));
        Assert.True(OcrImagePreprocessor.IsLikelyDarkBackground(bytes));
    }

    [Fact]
    public void IsLikelyDarkBackground_FalseForLightChrome()
    {
        var bytes = CreateSolidPng(80, 40, Color.FromArgb(245, 245, 245));
        Assert.False(OcrImagePreprocessor.IsLikelyDarkBackground(bytes));
    }

    [Fact]
    public void Preprocess_DarkHeaderCrop_BecomesLightDominant()
    {
        // Simulate WhatsApp dark header: dark bar + light glyph strokes.
        var bytes = CreateDarkHeaderWithLightText(120, 36);
        Assert.True(OcrImagePreprocessor.IsLikelyDarkBackground(bytes));

        var processed = OcrImagePreprocessor.Preprocess(bytes);
        Assert.NotEmpty(processed);
        Assert.True(MeanLuminance(processed) > 140,
            "After invert + pipeline, dark UI should become light-dominant for Windows OCR.");
    }

    [Fact]
    public void Preprocess_LightHeaderCrop_StaysLightDominant()
    {
        var bytes = CreateLightHeaderWithDarkText(120, 36);
        Assert.False(OcrImagePreprocessor.IsLikelyDarkBackground(bytes));

        var processed = OcrImagePreprocessor.Preprocess(bytes);
        Assert.NotEmpty(processed);
        Assert.True(MeanLuminance(processed) > 140,
            "Light-theme path must remain light-dominant (existing pipeline).");
    }

    [Fact]
    public void Preprocess_EmptyInput_ReturnsEmpty()
    {
        Assert.Empty(OcrImagePreprocessor.Preprocess([]));
        Assert.False(OcrImagePreprocessor.IsLikelyDarkBackground([]));
    }

    private static byte[] CreateSolidPng(int width, int height, Color color)
    {
        using var bmp = new Bitmap(width, height, PixelFormat.Format24bppRgb);
        using (var g = Graphics.FromImage(bmp))
            g.Clear(color);
        return ToPng(bmp);
    }

    private static byte[] CreateDarkHeaderWithLightText(int width, int height)
    {
        using var bmp = new Bitmap(width, height, PixelFormat.Format24bppRgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.FromArgb(18, 28, 34));
            using var pen = new Pen(Color.FromArgb(233, 237, 240), 2f);
            // Simple light strokes resembling text on dark chrome.
            g.DrawLine(pen, 10, height / 2, 50, height / 2);
            g.DrawLine(pen, 55, height / 3, 55, 2 * height / 3);
            g.DrawLine(pen, 60, height / 2, 100, height / 2);
        }

        return ToPng(bmp);
    }

    private static byte[] CreateLightHeaderWithDarkText(int width, int height)
    {
        using var bmp = new Bitmap(width, height, PixelFormat.Format24bppRgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.FromArgb(240, 242, 245));
            using var pen = new Pen(Color.FromArgb(17, 27, 33), 2f);
            g.DrawLine(pen, 10, height / 2, 50, height / 2);
            g.DrawLine(pen, 55, height / 3, 55, 2 * height / 3);
            g.DrawLine(pen, 60, height / 2, 100, height / 2);
        }

        return ToPng(bmp);
    }

    private static byte[] ToPng(Bitmap bmp)
    {
        using var ms = new MemoryStream();
        bmp.Save(ms, ImageFormat.Png);
        return ms.ToArray();
    }

    private static double MeanLuminance(byte[] pngBytes)
    {
        using var input = new MemoryStream(pngBytes);
        using var bmp = new Bitmap(input);
        long sum = 0;
        var count = 0;
        for (var y = 0; y < bmp.Height; y += 2)
        {
            for (var x = 0; x < bmp.Width; x += 2)
            {
                var c = bmp.GetPixel(x, y);
                sum += (c.R + c.G + c.B) / 3;
                count++;
            }
        }

        return count == 0 ? 0 : sum / (double)count;
    }
}
