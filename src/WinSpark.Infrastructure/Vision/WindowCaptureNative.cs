using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using WinSpark.Domain.Models.Vision;

namespace WinSpark.Infrastructure.Vision;

internal static class WindowCaptureNative
{
    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);

    [DllImport("user32.dll")]
    private static extern bool PrintWindow(IntPtr hWnd, IntPtr hdcBlt, uint nFlags);

    [DllImport("user32.dll")]
    private static extern IntPtr GetWindowDC(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left, Top, Right, Bottom;
        public int Width => Right - Left;
        public int Height => Bottom - Top;
    }

    public static byte[] CaptureWindow(long windowHandle)
    {
        if (windowHandle <= 0)
            return [];

        var hwnd = new IntPtr(windowHandle);
        if (!GetWindowRect(hwnd, out var rect) || rect.Width <= 0 || rect.Height <= 0)
            return [];

        using var bitmap = new Bitmap(rect.Width, rect.Height, PixelFormat.Format32bppArgb);
        using var graphics = Graphics.FromImage(bitmap);
        var hdc = graphics.GetHdc();
        try
        {
            PrintWindow(hwnd, hdc, 2);
        }
        finally
        {
            graphics.ReleaseHdc(hdc);
        }

        return EncodePng(bitmap);
    }

    public static byte[] CaptureRegion(long windowHandle, CaptureRegion region)
    {
        var full = CaptureWindow(windowHandle);
        if (full.Length == 0)
            return [];

        using var ms = new MemoryStream(full);
        using var source = new Bitmap(ms);
        var crop = new Rectangle(
            Math.Clamp(region.X, 0, source.Width - 1),
            Math.Clamp(region.Y, 0, source.Height - 1),
            Math.Clamp(region.Width, 1, source.Width),
            Math.Clamp(region.Height, 1, source.Height));
        if (crop.Right > source.Width) crop.Width = source.Width - crop.X;
        if (crop.Bottom > source.Height) crop.Height = source.Height - crop.Y;

        using var cropped = source.Clone(crop, source.PixelFormat);
        return EncodePng(cropped);
    }

    public static byte[] CaptureScreenRegion(CaptureRegion region)
    {
        using var bitmap = new Bitmap(region.Width, region.Height, PixelFormat.Format32bppArgb);
        using var graphics = Graphics.FromImage(bitmap);
        graphics.CopyFromScreen(region.X, region.Y, 0, 0, new Size(region.Width, region.Height), CopyPixelOperation.SourceCopy);
        return EncodePng(bitmap);
    }

    public static (int Width, int Height) GetWindowSize(long windowHandle)
    {
        if (windowHandle <= 0)
            return (0, 0);

        if (!GetWindowRect(new IntPtr(windowHandle), out var rect))
            return (0, 0);
        return (rect.Width, rect.Height);
    }

    private static byte[] EncodePng(Bitmap bitmap)
    {
        using var ms = new MemoryStream();
        bitmap.Save(ms, ImageFormat.Png);
        return ms.ToArray();
    }
}
