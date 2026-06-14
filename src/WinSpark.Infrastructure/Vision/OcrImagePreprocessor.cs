using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace WinSpark.Infrastructure.Vision;

public static class OcrImagePreprocessor
{
    private const int MaxDimension = 1400;
    private const int FullPipelinePixelLimit = 350_000;

    /// <summary>Upscale small badge crops without grayscale — keeps green badge digits readable.</summary>
    public static byte[] PreprocessColorBadgeCrop(byte[] imageBytes)
    {
        if (imageBytes.Length == 0)
            return imageBytes;

        try
        {
            using var input = new MemoryStream(imageBytes);
            using var bitmap = new Bitmap(input);
            var targetW = Math.Max(bitmap.Width * 3, 48);
            var targetH = Math.Max(bitmap.Height * 3, 48);
            var result = new Bitmap(targetW, targetH, PixelFormat.Format24bppRgb);
            using var g = Graphics.FromImage(result);
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.DrawImage(bitmap, 0, 0, targetW, targetH);
            using var output = new MemoryStream();
            result.Save(output, ImageFormat.Png);
            return output.ToArray();
        }
        catch
        {
            return imageBytes;
        }
    }

    public static byte[] Preprocess(byte[] imageBytes)
    {
        if (imageBytes.Length == 0)
            return imageBytes;

        try
        {
            using var input = new MemoryStream(imageBytes);
            using var bitmap = new Bitmap(input);
            using var scaled = ScaleDownIfNeeded(bitmap);
            using var gray = ToGrayscale(scaled);
            using var contrast = EnhanceContrast(gray, 1.35f);

            var useFullPipeline = scaled.Width * scaled.Height <= FullPipelinePixelLimit;
            using var processed = useFullPipeline ? ApplyLightThreshold(contrast) : contrast;

            using var output = new MemoryStream();
            processed.Save(output, ImageFormat.Png);
            return output.ToArray();
        }
        catch
        {
            return imageBytes;
        }
    }

    private static Bitmap ScaleDownIfNeeded(Bitmap source)
    {
        var maxSide = Math.Max(source.Width, source.Height);
        if (maxSide <= MaxDimension)
            return (Bitmap)source.Clone();

        var scale = MaxDimension / (double)maxSide;
        var w = Math.Max(1, (int)(source.Width * scale));
        var h = Math.Max(1, (int)(source.Height * scale));
        var result = new Bitmap(w, h, PixelFormat.Format24bppRgb);
        using var g = Graphics.FromImage(result);
        g.InterpolationMode = InterpolationMode.HighQualityBilinear;
        g.DrawImage(source, 0, 0, w, h);
        return result;
    }

    private static Bitmap ToGrayscale(Bitmap source)
    {
        var gray = new Bitmap(source.Width, source.Height, PixelFormat.Format24bppRgb);
        using var g = Graphics.FromImage(gray);
        var matrix = new ColorMatrix(new[]
        {
            new[] { 0.299f, 0.299f, 0.299f, 0, 0 },
            new[] { 0.587f, 0.587f, 0.587f, 0, 0 },
            new[] { 0.114f, 0.114f, 0.114f, 0, 0 },
            new[] { 0f, 0f, 0f, 1f, 0 },
            new[] { 0f, 0f, 0f, 0, 1f }
        });
        using var attributes = new ImageAttributes();
        attributes.SetColorMatrix(matrix);
        g.DrawImage(source, new Rectangle(0, 0, source.Width, source.Height), 0, 0, source.Width, source.Height, GraphicsUnit.Pixel, attributes);
        return gray;
    }

    private static Bitmap EnhanceContrast(Bitmap source, float factor)
    {
        var result = new Bitmap(source.Width, source.Height, PixelFormat.Format24bppRgb);
        using var g = Graphics.FromImage(result);
        var matrix = new ColorMatrix(new[]
        {
            new[] { factor, 0f, 0f, 0, 0 },
            new[] { 0f, factor, 0f, 0, 0 },
            new[] { 0f, 0f, factor, 0, 0 },
            new[] { 0f, 0f, 0f, 1f, 0 },
            new[] { 0.05f, 0.05f, 0.05f, 0, 1f }
        });
        using var attributes = new ImageAttributes();
        attributes.SetColorMatrix(matrix);
        g.DrawImage(source, new Rectangle(0, 0, source.Width, source.Height), 0, 0, source.Width, source.Height, GraphicsUnit.Pixel, attributes);
        return result;
    }

    private static Bitmap ApplyLightThreshold(Bitmap source)
    {
        var result = new Bitmap(source.Width, source.Height, PixelFormat.Format24bppRgb);
        var rect = new Rectangle(0, 0, source.Width, source.Height);
        var srcData = source.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
        var dstData = result.LockBits(rect, ImageLockMode.WriteOnly, PixelFormat.Format24bppRgb);
        try
        {
            var stride = srcData.Stride;
            var bytes = Math.Abs(stride) * source.Height;
            var srcBuffer = new byte[bytes];
            var dstBuffer = new byte[bytes];
            System.Runtime.InteropServices.Marshal.Copy(srcData.Scan0, srcBuffer, 0, bytes);

            var sum = 0L;
            var count = 0;
            for (var i = 0; i < bytes; i += 3)
            {
                sum += srcBuffer[i];
                count++;
            }
            var mean = count == 0 ? 128 : (int)(sum / count);

            for (var i = 0; i < bytes; i += 3)
            {
                var value = srcBuffer[i] > mean - 10 ? (byte)255 : (byte)0;
                dstBuffer[i] = value;
                dstBuffer[i + 1] = value;
                dstBuffer[i + 2] = value;
            }

            System.Runtime.InteropServices.Marshal.Copy(dstBuffer, 0, dstData.Scan0, bytes);
        }
        finally
        {
            source.UnlockBits(srcData);
            result.UnlockBits(dstData);
        }
        return result;
    }
}
