using System.Diagnostics;
using System.Text;
using WinSpark.Domain.Utilities;
using WinSpark.Infrastructure.Native;
using WinSpark.Infrastructure.Services.WhatsApp;

namespace WinSpark.Infrastructure.Connectors.WhatsApp;

/// <summary>
/// Briefly focuses WhatsApp for OCR/send, then restores the user's previous foreground window (usually winSpark).
/// </summary>
internal static class WhatsAppForegroundHelper
{
    public static long CaptureForegroundHandle() =>
        NativeMethods.GetForegroundWindow().ToInt64();

    public static long CaptureWinSparkRestoreHandle()
    {
        var main = Process.GetCurrentProcess().MainWindowHandle.ToInt64();
        if (main > 0 && WindowActionNativeMethods.IsWindow(new IntPtr(main)))
            return main;

        var currentPid = (uint)Process.GetCurrentProcess().Id;
        long titled = 0;
        long anyVisible = 0;
        NativeMethods.EnumWindows((hWnd, _) =>
        {
            if (!NativeMethods.IsWindowVisible(hWnd))
                return true;

            NativeMethods.GetWindowThreadProcessId(hWnd, out var pid);
            if (pid != currentPid)
                return true;

            anyVisible = hWnd.ToInt64();
            var title = GetWindowTitle(hWnd);
            if (title.Contains("winspark", StringComparison.OrdinalIgnoreCase))
            {
                titled = hWnd.ToInt64();
                return false;
            }

            return true;
        }, IntPtr.Zero);

        if (titled > 0)
            return titled;

        if (anyVisible > 0)
            return anyVisible;

        var foreground = NativeMethods.GetForegroundWindow();
        return IsWinSparkForeground(foreground) ? foreground.ToInt64() : 0;
    }

    public static (long WinSparkHandle, long PreviousForeground) CaptureBriefCaptureForegroundState() =>
        (CaptureWinSparkRestoreHandle(), CaptureForegroundHandle());

    public static bool RestoreWinSparkAfterBriefCapture(long winSparkHandle, long previousForeground = 0)
    {
        if (TryRestoreWinSpark(winSparkHandle, previousForeground))
            return true;

        Thread.Sleep(120);
        return TryRestoreWinSpark(winSparkHandle, previousForeground);
    }

    public static bool TryRestoreWinSpark(long winSparkHandle, long previousForeground = 0)
    {
        if (winSparkHandle > 0 && TryRestoreForeground(winSparkHandle))
            return true;

        if (previousForeground > 0 && TryRestoreForeground(previousForeground))
            return true;

        return TryRestoreCurrentProcessMainWindow();
    }

    public static bool IsWinSparkForeground(IntPtr foreground)
    {
        var processName = GetProcessName(foreground);
        return !string.IsNullOrWhiteSpace(processName) &&
               processName.Contains("winspark", StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsWhatsAppForegroundVerified(long targetHandle, IntPtr foreground)
    {
        if (IsWinSparkForeground(foreground))
            return false;

        if (targetHandle > 0 && foreground == new IntPtr(targetHandle))
            return true;

        var title = GetWindowTitle(foreground);
        var processName = GetProcessName(foreground);
        return WhatsAppWindowTitles.IsObservationTarget(processName, title);
    }

    public static bool IsCaptureForegroundReady(long targetHandle, IntPtr foreground)
    {
        if (IsWinSparkForeground(foreground))
            return false;

        if (targetHandle > 0 && foreground == new IntPtr(targetHandle))
            return true;

        var title = GetWindowTitle(foreground);
        var processName = GetProcessName(foreground);
        if (!WhatsAppWindowTitles.IsObservationTarget(processName, title))
            return false;

        return WhatsAppProcessHelper.IsDesktopProcessName(processName) ||
               WhatsAppWindowTitles.IsWebViewHostProcess(processName);
    }

    public static async Task<bool> EnsureWhatsAppForegroundAsync(
        long windowHandle,
        CancellationToken cancellationToken,
        int maxAttempts = 3,
        int settleDelayMs = 250)
    {
        if (windowHandle <= 0)
            return false;

        var handle = new IntPtr(windowHandle);
        if (!WindowActionNativeMethods.IsWindow(handle))
            return false;

        NativeMethods.GetWindowThreadProcessId(handle, out var targetProcessId);
        var currentThread = WindowActionNativeMethods.GetCurrentThreadId();

        for (var attempt = 0; attempt < maxAttempts; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (NativeMethods.IsIconic(handle))
                WindowActionNativeMethods.ShowWindow(handle, WindowActionNativeMethods.SW_RESTORE);

            var foreground = NativeMethods.GetForegroundWindow();
            if (!IsWhatsAppForegroundVerified(windowHandle, foreground))
            {
                var foregroundThread = NativeMethods.GetWindowThreadProcessId(foreground, out _);
                var attached = false;
                try
                {
                    if (foregroundThread != 0 && foregroundThread != currentThread)
                        attached = WindowActionNativeMethods.AttachThreadInput(currentThread, foregroundThread, true);

                    if (targetProcessId > 0)
                        WindowActionNativeMethods.AllowSetForegroundWindow(targetProcessId);

                    WindowActionNativeMethods.AllowSetForegroundWindow((uint)Process.GetCurrentProcess().Id);
                    WindowActionNativeMethods.SetForegroundWindow(handle);
                    WindowActionNativeMethods.BringWindowToTop(handle);

                    foreach (var alternate in GetAlternateFocusHandles(windowHandle))
                    {
                        if (alternate == windowHandle)
                            continue;

                        WindowActionNativeMethods.SetForegroundWindow(new IntPtr(alternate));
                        WindowActionNativeMethods.BringWindowToTop(new IntPtr(alternate));
                    }

                    TapMenuKeyForForeground();
                }
                finally
                {
                    if (attached)
                        WindowActionNativeMethods.AttachThreadInput(currentThread, foregroundThread, false);
                }
            }

            await Task.Delay(settleDelayMs, cancellationToken).ConfigureAwait(false);

            if (IsWhatsAppForegroundVerified(windowHandle, NativeMethods.GetForegroundWindow()))
                return true;
        }

        return IsWhatsAppForegroundVerified(windowHandle, NativeMethods.GetForegroundWindow());
    }

    /// <summary>
    /// Synchronous foreground for STA paste+Enter — uses AttachThreadInput like the async path.
    /// </summary>
    public static bool TryEnsureWhatsAppForegroundSync(long windowHandle, int maxAttempts = 5, int settleDelayMs = 200)
    {
        if (windowHandle <= 0)
            return false;

        var captureHandle = WhatsAppCaptureHandleResolver.ResolveCaptureBoundsHandle(windowHandle);
        if (captureHandle <= 0)
            captureHandle = windowHandle;

        var handle = new IntPtr(captureHandle);
        if (!WindowActionNativeMethods.IsWindow(handle))
            return false;

        var focusTargets = BuildFocusTargetHandles(windowHandle, captureHandle);
        NativeMethods.GetWindowThreadProcessId(handle, out var targetProcessId);
        var currentThread = WindowActionNativeMethods.GetCurrentThreadId();

        for (var attempt = 0; attempt < maxAttempts; attempt++)
        {
            if (NativeMethods.IsIconic(handle))
                WindowActionNativeMethods.ShowWindow(handle, WindowActionNativeMethods.SW_RESTORE);

            var foreground = NativeMethods.GetForegroundWindow();
            if (!IsCaptureForegroundReady(captureHandle, foreground))
            {
                var foregroundThread = NativeMethods.GetWindowThreadProcessId(foreground, out _);
                var attached = false;
                try
                {
                    if (foregroundThread != 0 && foregroundThread != currentThread)
                        attached = WindowActionNativeMethods.AttachThreadInput(currentThread, foregroundThread, true);

                    if (targetProcessId > 0)
                        WindowActionNativeMethods.AllowSetForegroundWindow(targetProcessId);

                    WindowActionNativeMethods.AllowSetForegroundWindow((uint)Process.GetCurrentProcess().Id);

                    foreach (var target in focusTargets)
                    {
                        var h = new IntPtr(target);
                        if (!WindowActionNativeMethods.IsWindow(h))
                            continue;

                        WindowActionNativeMethods.SetForegroundWindow(h);
                        WindowActionNativeMethods.BringWindowToTop(h);
                    }
                }
                finally
                {
                    if (attached)
                        WindowActionNativeMethods.AttachThreadInput(currentThread, foregroundThread, false);
                }
            }

            Thread.Sleep(settleDelayMs);

            foreground = NativeMethods.GetForegroundWindow();
            if (IsCaptureForegroundReady(captureHandle, foreground))
                return true;
        }

        return IsCaptureForegroundReady(captureHandle, NativeMethods.GetForegroundWindow());
    }

    private static List<long> BuildFocusTargetHandles(long windowHandle, long captureHandle)
    {
        var targets = new List<long> { captureHandle };

        var observation = WhatsAppCaptureHandleResolver.Resolve(windowHandle);
        if (observation > 0)
            targets.Add(observation);

        foreach (var alternate in GetAlternateFocusHandles(captureHandle))
            targets.Add(alternate);

        return targets.Distinct().Where(h => h > 0).ToList();
    }

    private static IEnumerable<long> GetAlternateFocusHandles(long windowHandle)
    {
        var handles = new List<long> { windowHandle };

        foreach (var name in WhatsAppProcessHelper.DesktopProcessNames)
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
                long main = 0;
                try
                {
                    main = proc.MainWindowHandle.ToInt64();
                }
                catch
                {
                    // Best-effort.
                }

                if (main > 0)
                    handles.Add(main);
            }
        }

        return handles.Distinct();
    }

    private static string GetWindowTitle(IntPtr handle)
    {
        try
        {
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

    private static string? GetProcessName(IntPtr handle)
    {
        try
        {
            NativeMethods.GetWindowThreadProcessId(handle, out var pid);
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

    public static bool TryRestoreForeground(long previousHandle)
    {
        if (previousHandle <= 0)
            return TryRestoreCurrentProcessMainWindow();

        var target = new IntPtr(previousHandle);
        if (!WindowActionNativeMethods.IsWindow(target))
            return TryRestoreCurrentProcessMainWindow();

        var current = NativeMethods.GetForegroundWindow();
        if (current == target)
            return true;

        var foregroundThread = NativeMethods.GetWindowThreadProcessId(current, out _);
        var targetThread = NativeMethods.GetWindowThreadProcessId(target, out var targetProcessId);
        var currentThread = WindowActionNativeMethods.GetCurrentThreadId();

        var attachedForeground = false;
        var attachedTarget = false;
        try
        {
            if (foregroundThread != 0 && foregroundThread != currentThread)
                attachedForeground = WindowActionNativeMethods.AttachThreadInput(currentThread, foregroundThread, true);

            if (targetThread != 0 && targetThread != currentThread && targetThread != foregroundThread)
                attachedTarget = WindowActionNativeMethods.AttachThreadInput(currentThread, targetThread, true);

            if (targetProcessId > 0)
                WindowActionNativeMethods.AllowSetForegroundWindow(targetProcessId);

            WindowActionNativeMethods.AllowSetForegroundWindow((uint)Process.GetCurrentProcess().Id);

            if (targetProcessId > 0 &&
                targetProcessId == (uint)Process.GetCurrentProcess().Id)
            {
                TapMenuKeyForForeground();
            }

            if (NativeMethods.IsIconic(target))
                WindowActionNativeMethods.ShowWindow(target, WindowActionNativeMethods.SW_RESTORE);

            WindowActionNativeMethods.SetForegroundWindow(target);
            WindowActionNativeMethods.BringWindowToTop(target);
            Thread.Sleep(80);

            return NativeMethods.GetForegroundWindow() == target;
        }
        finally
        {
            if (attachedTarget)
                WindowActionNativeMethods.AttachThreadInput(currentThread, targetThread, false);
            if (attachedForeground)
                WindowActionNativeMethods.AttachThreadInput(currentThread, foregroundThread, false);
        }
    }

    private static bool TryRestoreCurrentProcessMainWindow()
    {
        var handle = Process.GetCurrentProcess().MainWindowHandle;
        if (handle == IntPtr.Zero)
            return false;

        return TryRestoreForeground(handle.ToInt64());
    }

    /// <summary>Win11: phantom Alt tap helps SetForegroundWindow succeed for automation clicks.</summary>
    private static void TapMenuKeyForForeground()
    {
        var inputs = new[]
        {
            new WindowActionNativeMethods.INPUT
            {
                Type = WindowActionNativeMethods.INPUT_KEYBOARD,
                Data = new WindowActionNativeMethods.InputUnion
                {
                    Keyboard = new WindowActionNativeMethods.KEYBDINPUT
                    {
                        wVk = WindowActionNativeMethods.VK_MENU
                    }
                }
            },
            new WindowActionNativeMethods.INPUT
            {
                Type = WindowActionNativeMethods.INPUT_KEYBOARD,
                Data = new WindowActionNativeMethods.InputUnion
                {
                    Keyboard = new WindowActionNativeMethods.KEYBDINPUT
                    {
                        wVk = WindowActionNativeMethods.VK_MENU,
                        dwFlags = WindowActionNativeMethods.KEYEVENTF_KEYUP
                    }
                }
            }
        };

        _ = WindowActionNativeMethods.SendInput((uint)inputs.Length, inputs, System.Runtime.InteropServices.Marshal.SizeOf<WindowActionNativeMethods.INPUT>());
    }
}
