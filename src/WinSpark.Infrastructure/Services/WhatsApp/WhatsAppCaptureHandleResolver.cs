using System.Diagnostics;
using System.Text;
using WinSpark.Domain.Utilities;
using WinSpark.Infrastructure.Native;

namespace WinSpark.Infrastructure.Services.WhatsApp;

/// <summary>
/// Resolves a stable WhatsApp Desktop HWND suitable for screen-region capture.
/// Discovery may return child/auxiliary handles (e.g. "Non Client Input Sink Window") — never use those.
/// </summary>
internal static class WhatsAppCaptureHandleResolver
{
    public static long Resolve(long? preferredHandle = null)
    {
        var ranked = RankWhatsAppHandles(preferredHandle).ToList();
        foreach (var (handle, _) in ranked)
        {
            if (TryGetScreenBounds(handle, out _, out var w, out var h) && w >= 100 && h >= 100)
                return handle;
        }

        return ranked.FirstOrDefault().Handle;
    }

    public static long GetMainWindowHandle()
    {
        var best = FindBestWhatsAppWindow();
        if (best > 0)
            return best;

        try
        {
            var proc = Process.GetProcessesByName("WhatsApp").FirstOrDefault(p => p.MainWindowHandle != IntPtr.Zero);
            var main = proc?.MainWindowHandle.ToInt64() ?? 0;
            return IsAuxiliaryHandle(main) ? 0 : main;
        }
        catch
        {
            return 0;
        }
    }

    public static bool IsAuxiliaryHandle(long windowHandle)
    {
        if (windowHandle <= 0)
            return true;

        return WhatsAppWindowTitles.IsAuxiliary(GetWindowTitle(windowHandle));
    }

    public static IEnumerable<(long Handle, int Score)> RankWhatsAppHandles(long? preferredHandle = null)
    {
        var results = new Dictionary<long, int>();

        void Consider(long handle, int bonus)
        {
            if (handle <= 0 || IsAuxiliaryHandle(handle))
                return;

            if (!TryGetScreenBounds(handle, out NativeMethods.RECT _, out var w, out var h) || w < 100 || h < 100)
                return;

            var score = bonus + WhatsAppWindowTitles.ScoreChatWindow(GetWindowTitle(handle)) + (w * h / 1000);
            if (!results.TryGetValue(handle, out var existing) || score > existing)
                results[handle] = score;
        }

        Consider(FindBestWhatsAppWindow(), 10_000);
        Consider(GetMainWindowHandle(), 9_000);

        if (preferredHandle is > 0)
            Consider(preferredHandle.Value, 8_000);

        try
        {
            foreach (var proc in Process.GetProcessesByName("WhatsApp"))
            {
                if (proc.MainWindowHandle != IntPtr.Zero)
                    Consider(proc.MainWindowHandle.ToInt64(), 7_000);
            }
        }
        catch
        {
            // Best-effort.
        }

        return results
            .OrderByDescending(kv => kv.Value)
            .Select(kv => (kv.Key, kv.Value));
    }

    public static long FindBestWhatsAppWindow()
    {
        long bestHandle = 0;
        var bestScore = int.MinValue;

        NativeMethods.EnumWindows((hWnd, _) =>
        {
            if (!NativeMethods.IsWindowVisible(hWnd))
                return true;

            NativeMethods.GetWindowThreadProcessId(hWnd, out var pid);
            if (pid == 0)
                return true;

            string processName;
            try
            {
                processName = Process.GetProcessById((int)pid).ProcessName;
            }
            catch
            {
                return true;
            }

            if (!processName.Contains("WhatsApp", StringComparison.OrdinalIgnoreCase))
                return true;

            var handle = hWnd.ToInt64();
            if (IsAuxiliaryHandle(handle))
                return true;

            if (!TryGetScreenBounds(handle, out NativeMethods.RECT _, out var w, out var h) || w < 100 || h < 100)
                return true;

            var score = WhatsAppWindowTitles.ScoreChatWindow(GetWindowTitle(handle)) + (w * h / 1000);
            if (score > bestScore)
            {
                bestScore = score;
                bestHandle = handle;
            }

            return true;
        }, IntPtr.Zero);

        return bestHandle;
    }

    public static bool TryGetScreenBounds(long windowHandle, out NativeMethods.RECT screenRect, out int width, out int height)
    {
        screenRect = default;
        width = 0;
        height = 0;

        if (windowHandle <= 0)
            return false;

        var handle = new IntPtr(windowHandle);
        if (!WindowActionNativeMethods.IsWindow(handle))
            return false;

        if (NativeMethods.GetWindowRect(handle, out screenRect))
        {
            width = screenRect.Right - screenRect.Left;
            height = screenRect.Bottom - screenRect.Top;
            if (width >= 100 && height >= 100)
                return true;
        }

        if (!NativeMethods.GetClientRect(handle, out var clientRect))
            return false;

        width = clientRect.Right - clientRect.Left;
        height = clientRect.Bottom - clientRect.Top;
        if (width < 100 || height < 100)
            return false;

        var topLeft = new NativeMethods.POINT { X = 0, Y = 0 };
        if (!NativeMethods.ClientToScreen(handle, ref topLeft))
            return false;

        screenRect = new NativeMethods.RECT
        {
            Left = topLeft.X,
            Top = topLeft.Y,
            Right = topLeft.X + width,
            Bottom = topLeft.Y + height
        };
        return true;
    }

    private static string GetWindowTitle(long windowHandle)
    {
        try
        {
            var handle = new IntPtr(windowHandle);
            var len = NativeMethods.GetWindowTextLength(handle);
            if (len <= 0)
                return string.Empty;
            var sb = new StringBuilder(len + 1);
            _ = NativeMethods.GetWindowText(handle, sb, sb.Capacity);
            return sb.ToString();
        }
        catch
        {
            return string.Empty;
        }
    }
}
