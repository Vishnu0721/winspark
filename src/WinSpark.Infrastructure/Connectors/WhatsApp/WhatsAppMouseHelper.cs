using System.Runtime.InteropServices;
using WinSpark.Infrastructure.Native;

namespace WinSpark.Infrastructure.Connectors.WhatsApp;

internal static class WhatsAppMouseHelper
{
    public static void ClickScreen(int x, int y)
    {
        var screenW = WindowActionNativeMethods.GetSystemMetrics(WindowActionNativeMethods.SM_CXSCREEN);
        var screenH = WindowActionNativeMethods.GetSystemMetrics(WindowActionNativeMethods.SM_CYSCREEN);
        if (screenW <= 0 || screenH <= 0)
            return;

        var inputs = new[]
        {
            CreateMouseMove(x, y, screenW, screenH),
            CreateMouseButton(WindowActionNativeMethods.MOUSEEVENTF_LEFTDOWN),
            CreateMouseButton(WindowActionNativeMethods.MOUSEEVENTF_LEFTUP)
        };

        WindowActionNativeMethods.SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<WindowActionNativeMethods.INPUT>());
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
