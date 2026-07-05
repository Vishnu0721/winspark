using System.Runtime.InteropServices;
using WinSpark.Infrastructure.Native;
using WinSpark.Infrastructure.Services.WhatsApp;

namespace WinSpark.Infrastructure.Connectors.WhatsApp;

internal static class WhatsAppMouseHelper
{
    public static void ClickScreen(int x, int y) => _ = TryClickScreen(x, y);

    public static bool TryClickWhatsAppWindow(long windowHandle, int screenX, int screenY)
    {
        if (!IsClickInsideWindow(windowHandle, screenX, screenY))
            return false;

        if (WhatsAppConversationStateHelper.IsClickOnChatHeader(windowHandle, screenX, screenY))
            return false;

        var foreground = NativeMethods.GetForegroundWindow();
        if (!WhatsAppForegroundHelper.IsCaptureForegroundReady(windowHandle, foreground))
        {
            if (!WhatsAppKeyboardAutomation.FocusWindow(windowHandle))
                return false;

            foreground = NativeMethods.GetForegroundWindow();
            if (!WhatsAppForegroundHelper.IsCaptureForegroundReady(windowHandle, foreground))
                return false;
        }

        return TryClickScreen(screenX, screenY);
    }

    public static bool TryDoubleClickWhatsAppWindow(long windowHandle, int screenX, int screenY)
    {
        if (!TryClickWhatsAppWindow(windowHandle, screenX, screenY))
            return false;

        Thread.Sleep(120);
        return TryClickWhatsAppWindow(windowHandle, screenX, screenY);
    }

    private static bool IsClickInsideWindow(long windowHandle, int screenX, int screenY)
    {
        var boundsHandle = WhatsAppCaptureHandleResolver.ResolveCaptureBoundsHandle(windowHandle);
        if (boundsHandle <= 0)
            boundsHandle = windowHandle;

        if (!WhatsAppCaptureHandleResolver.TryGetScreenBounds(boundsHandle, out var rect, out _, out _))
            return false;

        return screenX >= rect.Left && screenX <= rect.Right &&
               screenY >= rect.Top && screenY <= rect.Bottom;
    }

    private static bool TryClickScreen(int x, int y)
    {
        var screenW = WindowActionNativeMethods.GetSystemMetrics(WindowActionNativeMethods.SM_CXSCREEN);
        var screenH = WindowActionNativeMethods.GetSystemMetrics(WindowActionNativeMethods.SM_CYSCREEN);
        if (screenW <= 0 || screenH <= 0)
            return false;

        var inputs = new[]
        {
            CreateMouseMove(x, y, screenW, screenH),
            CreateMouseButton(WindowActionNativeMethods.MOUSEEVENTF_LEFTDOWN),
            CreateMouseButton(WindowActionNativeMethods.MOUSEEVENTF_LEFTUP)
        };

        return WindowActionNativeMethods.SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<WindowActionNativeMethods.INPUT>()) > 0;
    }

    private static WindowActionNativeMethods.INPUT CreateMouseMove(int x, int y, int screenW, int screenH) => new()
    {
        Type = WindowActionNativeMethods.INPUT_MOUSE,
        Data = new WindowActionNativeMethods.InputUnion
        {
            Mouse = new WindowActionNativeMethods.MOUSEINPUT
            {
                dx = x * 65535 / screenW,
                dy = y * 65535 / screenH,
                dwFlags = WindowActionNativeMethods.MOUSEEVENTF_ABSOLUTE | WindowActionNativeMethods.MOUSEEVENTF_MOVE
            }
        }
    };

    private static WindowActionNativeMethods.INPUT CreateMouseButton(uint flag) => new()
    {
        Type = WindowActionNativeMethods.INPUT_MOUSE,
        Data = new WindowActionNativeMethods.InputUnion
        {
            Mouse = new WindowActionNativeMethods.MOUSEINPUT { dwFlags = flag }
        }
    };
}
