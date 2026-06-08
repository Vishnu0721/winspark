using System.Collections.Concurrent;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WinSpark.Infrastructure.Native;

namespace WinSpark.Infrastructure.Services;

public sealed class ApplicationIconService
{
    private readonly ConcurrentDictionary<string, ImageSource?> _iconCache = new(StringComparer.OrdinalIgnoreCase);

    public ImageSource? GetIconForExecutable(string? executablePath)
    {
        if (string.IsNullOrWhiteSpace(executablePath) || !File.Exists(executablePath))
            return null;

        return _iconCache.GetOrAdd(executablePath, ExtractIcon);
    }

    private static ImageSource? ExtractIcon(string executablePath)
    {
        IntPtr hIcon = IntPtr.Zero;
        try
        {
            hIcon = NativeMethods.ExtractIcon(IntPtr.Zero, executablePath, 0);
            if (hIcon == IntPtr.Zero || hIcon == new IntPtr(1))
                return null;

            using var icon = Icon.FromHandle(hIcon);
            return Imaging.CreateBitmapSourceFromHIcon(
                icon.Handle,
                Int32Rect.Empty,
                BitmapSizeOptions.FromEmptyOptions());
        }
        catch
        {
            return null;
        }
        finally
        {
            if (hIcon != IntPtr.Zero && hIcon != new IntPtr(1))
                NativeMethods.DestroyIcon(hIcon);
        }
    }
}
