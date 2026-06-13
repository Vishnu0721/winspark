using System.Drawing;
using System.Drawing.Imaging;
using WinSpark.Domain.Models.AI;

namespace WinSpark.Infrastructure.Services.WhatsApp;

internal static class WhatsAppCaptureImageAnnotator
{
    public static string SaveAnnotatedCapture(
        byte[] imageBytes,
        WhatsAppCaptureRegionBounds bounds,
        string strategyName,
        long windowHandle)
    {
        if (imageBytes.Length == 0)
            return string.Empty;

        try
        {
            var dir = Path.Combine(Path.GetTempPath(), "winspark", "capture");
            Directory.CreateDirectory(dir);

            var fileName = $"wa_{windowHandle}_{strategyName}_{DateTime.UtcNow:yyyyMMdd_HHmmss_fff}.png"
                .Replace(' ', '_');
            var path = Path.Combine(dir, fileName);

            using var ms = new MemoryStream(imageBytes);
            using var bitmap = new Bitmap(ms);
            using var graphics = Graphics.FromImage(bitmap);

            using var messagePen = new Pen(Color.Lime, 3);
            using var headerPen = new Pen(Color.Cyan, 2);
            using var composePen = new Pen(Color.Orange, 2);

            // Region bounds are screen coords; image is cropped to message area for screen capture.
            // Draw inner frame for message area (full image) and label.
            graphics.DrawRectangle(messagePen, 1, 1, bitmap.Width - 2, bitmap.Height - 2);
            graphics.DrawString($"MSG {strategyName}", SystemFonts.DefaultFont, Brushes.Lime, 4, 4);

            bitmap.Save(path, ImageFormat.Png);
            return path;
        }
        catch
        {
            return string.Empty;
        }
    }

    public static string SaveFullWindowDiagnostic(
        byte[] imageBytes,
        WhatsAppCaptureRegionBounds bounds,
        string strategyName,
        long windowHandle)
    {
        if (imageBytes.Length == 0)
            return string.Empty;

        try
        {
            var dir = Path.Combine(Path.GetTempPath(), "winspark", "capture");
            Directory.CreateDirectory(dir);

            var fileName = $"wa_diag_{windowHandle}_{strategyName}_{DateTime.UtcNow:yyyyMMdd_HHmmss_fff}.png"
                .Replace(' ', '_');
            var path = Path.Combine(dir, fileName);

            using var ms = new MemoryStream(imageBytes);
            using var bitmap = new Bitmap(ms);
            using var graphics = Graphics.FromImage(bitmap);

            using var windowPen = new Pen(Color.Yellow, 2);
            graphics.DrawRectangle(windowPen, 0, 0, bitmap.Width - 1, bitmap.Height - 1);
            graphics.DrawString($"DIAG PrintWindow — {strategyName}", SystemFonts.DefaultFont, Brushes.Yellow, 4, 4);

            bitmap.Save(path, ImageFormat.Png);
            return path;
        }
        catch
        {
            return string.Empty;
        }
    }
}
