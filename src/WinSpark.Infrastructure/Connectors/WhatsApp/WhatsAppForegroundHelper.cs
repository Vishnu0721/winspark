using System.Diagnostics;
using WinSpark.Infrastructure.Native;

namespace WinSpark.Infrastructure.Connectors.WhatsApp;

/// <summary>
/// Briefly focuses WhatsApp for OCR/send, then restores the user's previous foreground window (usually winSpark).
/// </summary>
internal static class WhatsAppForegroundHelper
{
    public static long CaptureForegroundHandle() =>
        NativeMethods.GetForegroundWindow().ToInt64();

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
}
