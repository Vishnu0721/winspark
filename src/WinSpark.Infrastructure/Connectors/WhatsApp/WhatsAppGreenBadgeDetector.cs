using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace WinSpark.Infrastructure.Connectors.WhatsApp;

/// <summary>
/// Finds WhatsApp unread green badge circles in a color screen capture.
/// </summary>
internal static class WhatsAppGreenBadgeDetector
{
    private const int MinGreenPixelsPerBadge = 10;
    private const int RowBandPx = 12;
    private const int MinBadgeSizePx = 6;
    private const int MaxBadgeSizePx = 32;
    private const int MinBadgeSeparationPx = 44;

    private const double ChatBadgeLeftRatio = 0.08;
    private const double ChatBadgeRightRatio = 0.36;
    private const double ChatTopRatio = 0.16;

    private const double NavBadgeLeftRatio = 0.02;
    private const double NavBadgeRightRatio = 0.09;
    private const double NavTopRatio = 0.05;
    private const double NavBottomRatio = 0.14;

    internal sealed record ScanResult(
        int NavUnreadChatCount,
        WhatsAppGreenBadgeHit? NavBadge,
        IReadOnlyList<WhatsAppGreenBadgeHit> ChatListBadges);

    internal static ScanResult Scan(byte[] imageBytes, int windowWidth, int windowHeight)
    {
        if (imageBytes.Length == 0 || windowWidth <= 0 || windowHeight <= 0)
            return new ScanResult(0, null, []);

        try
        {
            using var input = new MemoryStream(imageBytes);
            using var bitmap = new Bitmap(input);
            if (bitmap.Width <= 0 || bitmap.Height <= 0)
                return new ScanResult(0, null, []);

            var scaleX = bitmap.Width / (double)windowWidth;
            var scaleY = bitmap.Height / (double)windowHeight;

            var navHits = ScanZone(
                bitmap,
                (int)(windowWidth * NavBadgeLeftRatio * scaleX),
                (int)(windowWidth * NavBadgeRightRatio * scaleX),
                (int)(windowHeight * NavTopRatio * scaleY),
                (int)(windowHeight * NavBottomRatio * scaleY),
                scaleX,
                scaleY);

            var chatTop = (int)(windowHeight * ChatTopRatio * scaleY);
            var chatBottom = (int)(windowHeight * 0.98 * scaleY);
            var chatHits = ScanZone(
                bitmap,
                (int)(windowWidth * ChatBadgeLeftRatio * scaleX),
                (int)(windowWidth * ChatBadgeRightRatio * scaleX),
                chatTop,
                chatBottom,
                scaleX,
                scaleY);

            var navBadge = navHits.FirstOrDefault();
            var navCount = navBadge?.UnreadCount ?? 0;
            if (navCount <= 0 && navBadge is not null)
                navCount = 1;

            chatHits = chatHits
                .Where(h => h.CenterX >= windowWidth * 0.14 && h.CenterX <= windowWidth * 0.36)
                .OrderBy(h => h.CenterY)
                .ToList();

            return new ScanResult(navCount, navBadge, chatHits);
        }
        catch
        {
            return new ScanResult(0, null, []);
        }
    }

    internal static IReadOnlyList<WhatsAppGreenBadgeHit> Detect(byte[] imageBytes, int windowWidth, int windowHeight) =>
        Scan(imageBytes, windowWidth, windowHeight).ChatListBadges;

    private static List<WhatsAppGreenBadgeHit> ScanZone(
        Bitmap bitmap,
        int zoneLeft,
        int zoneRight,
        int zoneTop,
        int zoneBottom,
        double scaleX,
        double scaleY)
    {
        var bandHits = new List<(int CenterX, int CenterY, int PixelCount)>();
        var rect = new Rectangle(0, 0, bitmap.Width, bitmap.Height);
        var data = bitmap.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);

        try
        {
            var stride = data.Stride;
            var bytes = new byte[stride * bitmap.Height];
            Marshal.Copy(data.Scan0, bytes, 0, bytes.Length);

            for (var y = zoneTop; y < zoneBottom; y += RowBandPx)
            {
                var bandBottom = Math.Min(y + RowBandPx, zoneBottom);
                var greenPixels = new List<(int X, int Y)>();

                for (var py = y; py < bandBottom; py++)
                {
                    var rowOffset = py * stride;
                    for (var x = zoneLeft; x < zoneRight && x < bitmap.Width; x++)
                    {
                        var i = rowOffset + x * 3;
                        if (i + 2 >= bytes.Length)
                            continue;

                        var b = bytes[i];
                        var g = bytes[i + 1];
                        var r = bytes[i + 2];
                        if (IsWhatsAppGreen(r, g, b))
                            greenPixels.Add((x, py));
                    }
                }

                if (greenPixels.Count < 6)
                    continue;

                bandHits.Add((
                    (int)greenPixels.Average(p => p.X),
                    (int)greenPixels.Average(p => p.Y),
                    greenPixels.Count));
            }
        }
        finally
        {
            bitmap.UnlockBits(data);
        }

        var merged = new List<(int CenterX, int CenterY, int PixelCount)>();
        foreach (var hit in bandHits.OrderBy(h => h.CenterY))
        {
            var matchIndex = merged.FindIndex(m =>
                Math.Abs(m.CenterY - hit.CenterY) <= 36 &&
                Math.Abs(m.CenterX - hit.CenterX) <= 24);

            if (matchIndex >= 0)
            {
                var current = merged[matchIndex];
                var totalPixels = current.PixelCount + hit.PixelCount;
                merged[matchIndex] = (
                    (current.CenterX + hit.CenterX) / 2,
                    (current.CenterY + hit.CenterY) / 2,
                    totalPixels);
            }
            else
            {
                merged.Add(hit);
            }
        }

        var results = new List<WhatsAppGreenBadgeHit>();
        foreach (var hit in merged.OrderBy(h => h.CenterY))
        {
            if (hit.PixelCount < MinGreenPixelsPerBadge)
                continue;

            if (results.Any(r => Math.Abs(r.ImageCenterY - hit.CenterY) < MinBadgeSeparationPx))
                continue;

            results.Add(new WhatsAppGreenBadgeHit
            {
                CenterX = (int)(hit.CenterX / scaleX),
                CenterY = (int)(hit.CenterY / scaleY),
                ImageCenterX = hit.CenterX,
                ImageCenterY = hit.CenterY,
                ImageWidth = bitmap.Width,
                ImageHeight = bitmap.Height
            });
        }

        return results;
    }

    internal static byte[] CropBadgePatch(byte[] imageBytes, WhatsAppGreenBadgeHit hit, int padding = 14)
    {
        if (imageBytes.Length == 0)
            return [];

        try
        {
            using var input = new MemoryStream(imageBytes);
            using var source = new Bitmap(input);

            var left = Math.Max(0, hit.ImageCenterX - padding);
            var top = Math.Max(0, hit.ImageCenterY - padding);
            var right = Math.Min(source.Width, hit.ImageCenterX + padding);
            var bottom = Math.Min(source.Height, hit.ImageCenterY + padding);
            var width = Math.Max(1, right - left);
            var height = Math.Max(1, bottom - top);

            using var crop = source.Clone(new Rectangle(left, top, width, height), PixelFormat.Format24bppRgb);
            using var output = new MemoryStream();
            crop.Save(output, ImageFormat.Png);
            return output.ToArray();
        }
        catch
        {
            return [];
        }
    }

    internal static int ParseBadgeDigit(string? text)
    {
        var trimmed = text?.Trim() ?? string.Empty;
        if (int.TryParse(trimmed, out var count) && count is > 0 and <= 99)
            return count;

        var digits = new string(trimmed.Where(char.IsDigit).ToArray());
        if (int.TryParse(digits, out count) && count is > 0 and <= 99)
            return count;

        return 0;
    }

    private static bool IsWhatsAppGreen(byte r, byte g, byte b) =>
        g >= 100 &&
        g >= r + 15 &&
        g >= b + 8 &&
        r <= 120 &&
        b <= 140;
}

internal sealed class WhatsAppGreenBadgeHit
{
    public int CenterX { get; init; }
    public int CenterY { get; init; }
    public int ImageCenterX { get; init; }
    public int ImageCenterY { get; init; }
    public int ImageWidth { get; init; }
    public int ImageHeight { get; init; }
    public int UnreadCount { get; set; } = 1;
}
