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
            if (IsResolvableHandle(handle))
                return handle;
        }

        if (preferredHandle is > 0 && IsResolvableHandle(preferredHandle.Value))
            return preferredHandle.Value;

        return ranked.Count > 0 ? ranked[0].Handle : 0;
    }

    public static bool TryResolve(long? preferredHandle, out long handle)
    {
        handle = Resolve(preferredHandle);
        return handle > 0;
    }

    /// <summary>
    /// WebView2 hosts carry the best title but the outer Root shell has reliable screen bounds for OCR.
    /// </summary>
    public static long ResolveCaptureBoundsHandle(long? preferredHandle = null)
    {
        var observation = Resolve(preferredHandle);
        if (observation <= 0)
            return 0;

        if (!WhatsAppWindowTitles.IsWebViewHostProcess(GetProcessName(observation)))
            return observation;

        long bestHandle = observation;
        var bestArea = 0L;
        foreach (var (handle, _) in RankWhatsAppHandles(preferredHandle ?? observation))
        {
            if (!WhatsAppProcessHelper.IsDesktopProcessName(GetProcessName(handle)))
                continue;

            if (!TryGetScreenBounds(handle, out _, out var w, out var h))
                continue;

            var area = (long)w * h;
            if (area > bestArea)
            {
                bestArea = area;
                bestHandle = handle;
            }
        }

        return bestHandle;
    }

    public static long GetMainWindowHandle()
    {
        var best = FindBestWhatsAppWindow();
        if (best > 0)
            return best;

        foreach (var proc in GetWhatsAppProcesses())
        {
            try
            {
                var main = proc.MainWindowHandle.ToInt64();
                if (IsUsableCaptureHandle(main))
                    return main;
            }
            catch
            {
                // Best-effort.
            }
        }

        return 0;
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

            if (!WindowActionNativeMethods.IsWindow(new IntPtr(handle)))
                return;

            var isMinimized = NativeMethods.IsIconic(new IntPtr(handle));
            var hasBounds = TryGetScreenBounds(handle, out NativeMethods.RECT _, out var w, out var h) && w >= 100 && h >= 100;
            if (!hasBounds && !isMinimized)
                return;

            var sizeScore = hasBounds ? w * h / 1000 : isMinimized ? 250 : 0;
            var score = bonus + WhatsAppWindowTitles.ScoreObservationWindow(GetProcessName(handle), GetWindowTitle(handle)) + sizeScore;
            if (!results.TryGetValue(handle, out var existing) || score > existing)
                results[handle] = score;
        }

        Consider(FindBestWhatsAppWindow(), 10_000);
        Consider(GetMainWindowHandle(), 9_000);

        if (preferredHandle is > 0)
            Consider(preferredHandle.Value, 8_000);

        foreach (var proc in GetWhatsAppProcesses())
        {
            try
            {
                if (proc.MainWindowHandle != IntPtr.Zero)
                    Consider(proc.MainWindowHandle.ToInt64(), 7_000);
            }
            catch
            {
                // Best-effort.
            }
        }

        return results
            .OrderByDescending(kv => kv.Value)
            .Select(kv => (kv.Key, kv.Value));
    }

    public static long FindBestWhatsAppWindow()
    {
        var visible = FindBestWhatsAppWindow(requireVisible: true);
        return visible > 0 ? visible : FindBestWhatsAppWindow(requireVisible: false);
    }

    private static long FindBestWhatsAppWindow(bool requireVisible)
    {
        long bestHandle = 0;
        var bestScore = int.MinValue;
        var whatsAppPids = GetWhatsAppProcessIds();

        NativeMethods.EnumWindows((hWnd, _) =>
        {
            if (requireVisible && !NativeMethods.IsWindowVisible(hWnd))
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

            var title = GetWindowTitle(hWnd.ToInt64());
            var isWebViewHost = WhatsAppWindowTitles.IsWebViewHostProcess(processName) &&
                                title.Contains("WhatsApp", StringComparison.OrdinalIgnoreCase);
            var isWhatsAppProcess = processName.Contains("WhatsApp", StringComparison.OrdinalIgnoreCase) ||
                                    whatsAppPids.Contains((int)pid);
            var isWhatsAppShell = processName.Contains("ApplicationFrameHost", StringComparison.OrdinalIgnoreCase) &&
                                  title.Contains("WhatsApp", StringComparison.OrdinalIgnoreCase);
            var isWhatsAppHost = title.Contains("WhatsApp", StringComparison.OrdinalIgnoreCase) &&
                                 !WhatsAppWindowTitles.IsAuxiliary(title);

            if (!isWhatsAppProcess && !isWhatsAppShell && !isWhatsAppHost && !isWebViewHost)
                return true;

            var handle = hWnd.ToInt64();
            if (IsAuxiliaryHandle(handle) && !isWhatsAppShell && !isWhatsAppHost && !isWebViewHost)
                return true;

            var isMinimized = NativeMethods.IsIconic(hWnd);
            var hasBounds = TryGetScreenBounds(handle, out NativeMethods.RECT _, out var w, out var h) && w >= 100 && h >= 100;
            if (!hasBounds)
            {
                if (isWebViewHost && !isMinimized)
                {
                    w = 800;
                    h = 600;
                }
                else if (!isMinimized)
                {
                    return true;
                }
                else
                {
                    w = 800;
                    h = 600;
                }
            }

            var score = WhatsAppWindowTitles.ScoreObservationWindow(processName, title) + (w * h / 1000);
            if (isWhatsAppShell)
                score += 500;
            if (string.IsNullOrWhiteSpace(title) && w >= 400 && h >= 400)
                score += 300;
            if (!requireVisible)
                score -= 500;
            if (isWebViewHost && !NativeMethods.IsWindowVisible(hWnd))
                score -= 250;

            if (score > bestScore)
            {
                bestScore = score;
                bestHandle = handle;
            }

            return true;
        }, IntPtr.Zero);

        return bestHandle;
    }

    public static bool IsResolvableHandle(long windowHandle)
    {
        if (windowHandle <= 0)
            return false;

        var handle = new IntPtr(windowHandle);
        if (!WindowActionNativeMethods.IsWindow(handle))
            return false;

        return !IsAuxiliaryHandle(windowHandle);
    }

    public static bool IsUsableCaptureHandle(long windowHandle)
    {
        if (!IsResolvableHandle(windowHandle))
            return false;

        var handle = new IntPtr(windowHandle);
        if (NativeMethods.IsIconic(handle))
            return true;

        return TryGetScreenBounds(windowHandle, out _, out var w, out var h) && w >= 100 && h >= 100;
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

    private static HashSet<int> GetWhatsAppProcessIds()
    {
        var ids = new HashSet<int>();
        foreach (var proc in GetWhatsAppProcesses())
        {
            try
            {
                ids.Add(proc.Id);
            }
            catch
            {
                // Best-effort.
            }
        }

        return ids;
    }

    private static IEnumerable<Process> GetWhatsAppProcesses()
    {
        var seen = new HashSet<int>();
        foreach (var name in new[] { "WhatsApp", "WhatsApp.Root" })
        {
            Process[] processes;
            try
            {
                processes = Process.GetProcessesByName(name);
            }
            catch
            {
                continue;
            }

            foreach (var proc in processes)
            {
                if (seen.Add(proc.Id))
                    yield return proc;
            }
        }

        Process[] all;
        try
        {
            all = Process.GetProcesses();
        }
        catch
        {
            yield break;
        }

        foreach (var proc in all)
        {
            Process? candidate = null;
            try
            {
                if (!proc.ProcessName.Contains("WhatsApp", StringComparison.OrdinalIgnoreCase))
                    continue;

                if (seen.Add(proc.Id))
                    candidate = proc;
            }
            catch
            {
                // Access denied for some processes.
            }

            if (candidate is not null)
                yield return candidate;
        }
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

    private static string? GetProcessName(long windowHandle)
    {
        try
        {
            NativeMethods.GetWindowThreadProcessId(new IntPtr(windowHandle), out var pid);
            if (pid == 0)
                return null;

            using var proc = Process.GetProcessById((int)pid);
            return proc.ProcessName;
        }
        catch
        {
            return null;
        }
    }
}
