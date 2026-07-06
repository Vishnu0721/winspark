using System.Diagnostics;
using System.Text;
using WinSpark.Infrastructure.Native;

namespace WinSpark.Infrastructure.Connectors.Observation;

/// <summary>
/// Reliable winSpark foreground restore after read-only Monitor capture on other apps.
/// Isolated from WhatsApp automation — same Win32 techniques, separate code path.
/// </summary>
internal static class WinSparkObservationForegroundHelper
{
    internal static long CaptureWinSparkHandle()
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

        return anyVisible > 0 ? anyVisible : 0;
    }

    internal static void RestoreWinSparkAfterMonitor(long winSparkHandle, long previousForeground)
    {
        var target = ResolveRestoreHandle(winSparkHandle, previousForeground);
        if (target <= 0)
        {
            _ = TryRestoreCurrentProcessMainWindow();
            return;
        }

        if (TryRestoreForeground(target))
            return;

        Thread.Sleep(120);
        if (TryRestoreForeground(target))
            return;

        if (previousForeground > 0 &&
            previousForeground != target &&
            IsWinSparkHandle(previousForeground))
        {
            TryRestoreForeground(previousForeground);
        }
    }

    private static long ResolveRestoreHandle(long winSparkHandle, long previousForeground)
    {
        if (winSparkHandle > 0)
            return winSparkHandle;

        if (previousForeground > 0 && IsWinSparkHandle(previousForeground))
            return previousForeground;

        return CaptureWinSparkHandle();
    }

    private static bool IsWinSparkHandle(long handle)
    {
        if (handle <= 0)
            return false;

        var hwnd = new IntPtr(handle);
        if (!WindowActionNativeMethods.IsWindow(hwnd))
            return false;

        NativeMethods.GetWindowThreadProcessId(hwnd, out var pid);
        if (pid == (uint)Process.GetCurrentProcess().Id)
            return true;

        var processName = GetProcessName(hwnd);
        return !string.IsNullOrWhiteSpace(processName) &&
               processName.Contains("winspark", StringComparison.OrdinalIgnoreCase);
    }

    private static bool TryRestoreForeground(long handle)
    {
        if (handle <= 0)
            return TryRestoreCurrentProcessMainWindow();

        var target = new IntPtr(handle);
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

            if (targetProcessId == (uint)Process.GetCurrentProcess().Id)
                TapMenuKeyForForeground();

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

    private static string GetWindowTitle(IntPtr hWnd)
    {
        var length = NativeMethods.GetWindowTextLength(hWnd);
        if (length <= 0)
            return string.Empty;

        var builder = new StringBuilder(length + 1);
        _ = NativeMethods.GetWindowText(hWnd, builder, builder.Capacity);
        return builder.ToString();
    }

    private static string? GetProcessName(IntPtr hWnd)
    {
        try
        {
            NativeMethods.GetWindowThreadProcessId(hWnd, out var pid);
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

        _ = WindowActionNativeMethods.SendInput(
            (uint)inputs.Length,
            inputs,
            System.Runtime.InteropServices.Marshal.SizeOf<WindowActionNativeMethods.INPUT>());
    }
}
