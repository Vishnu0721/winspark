using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using WinSpark.Infrastructure.Native;

namespace WinSpark.Infrastructure.Connectors.WhatsApp;

/// <summary>
/// Keyboard and mouse fallback for WhatsApp Desktop WebView2, where UIA cannot reach the compose box.
/// </summary>
internal static class WhatsAppKeyboardAutomation
{
    public const string StrategyName = "KeyboardCompose";

    public static bool IsAvailable(long windowHandle, bool webViewLoaded) =>
        webViewLoaded && windowHandle != 0 && WindowActionNativeMethods.IsWindow(new IntPtr(windowHandle));

    public static bool FocusWindow(long windowHandle)
    {
        var handle = new IntPtr(windowHandle);
        if (!WindowActionNativeMethods.IsWindow(handle))
            return false;

        if (NativeMethods.IsIconic(handle))
            WindowActionNativeMethods.ShowWindow(handle, WindowActionNativeMethods.SW_RESTORE);

        WindowActionNativeMethods.SetForegroundWindow(handle);
        WindowActionNativeMethods.BringWindowToTop(handle);
        Thread.Sleep(120);
        return true;
    }

    /// <summary>Scroll WhatsApp chat to the newest messages before OCR capture.</summary>
    public static bool ScrollChatToBottom(long windowHandle)
    {
        if (!FocusWindow(windowHandle))
            return false;

        if (!NativeMethods.GetWindowRect(new IntPtr(windowHandle), out var rect))
            return false;

        var width = rect.Right - rect.Left;
        var height = rect.Bottom - rect.Top;
        if (width < 100 || height < 100)
            return false;

        var x = rect.Left + width * 60 / 100;
        var y = rect.Top + height * 55 / 100;
        ClickScreen(x, y);
        Thread.Sleep(100);

        SendChord(WindowActionNativeMethods.VK_CONTROL, WindowActionNativeMethods.VK_END);
        Thread.Sleep(250);
        return true;
    }

    public static bool FocusComposeArea(long windowHandle)
    {
        if (!FocusWindow(windowHandle))
            return false;

        if (!NativeMethods.GetWindowRect(new IntPtr(windowHandle), out var rect))
            return false;

        var width = rect.Right - rect.Left;
        var height = rect.Bottom - rect.Top;
        if (width < 100 || height < 100)
            return false;

        // Compose box sits at the bottom of the conversation panel (right side).
        var x = rect.Left + width * 72 / 100;
        var y = rect.Top + height * 92 / 100;
        ClickScreen(x, y);
        Thread.Sleep(80);
        return true;
    }

    public static bool InsertText(long windowHandle, string text)
    {
        if (string.IsNullOrEmpty(text))
            return false;

        WhatsAppOperationTrace.Instance.PreSendTitle = GetWindowTitle(windowHandle);

        if (!FocusComposeArea(windowHandle))
            return false;

        return SendUnicodeText(text);
    }

    public static bool SendMessage(long windowHandle)
    {
        Thread.Sleep(500);

        if (!FocusComposeArea(windowHandle))
            return false;

        Thread.Sleep(200);

        SendVirtualKey(WindowActionNativeMethods.VK_RETURN);

        Thread.Sleep(800);

        CapturePostSendEvidence(windowHandle);

        WhatsAppOperationTrace.Instance.SendTriggered = true;
        WhatsAppOperationTrace.Instance.LastSendUtc = DateTime.UtcNow;
        WhatsAppOperationTrace.Instance.SendMethod = "KeyboardEnter";

        return true;
    }

    internal static void SendSelectAll(long windowHandle)
    {
        _ = windowHandle;
        SendChord(WindowActionNativeMethods.VK_CONTROL, 0x41);
    }

    internal static bool SendUnicodeTextPublic(string text) => SendUnicodeText(text);

    internal static void SendVirtualKeyPublic(ushort virtualKey) => SendVirtualKey(virtualKey);

    private static string GetWindowTitle(long windowHandle)
    {
        var handle = new IntPtr(windowHandle);
        if (!WindowActionNativeMethods.IsWindow(handle))
            return string.Empty;

        var length = NativeMethods.GetWindowTextLength(handle);
        if (length <= 0)
            return string.Empty;

        var builder = new StringBuilder(length + 1);
        _ = NativeMethods.GetWindowText(handle, builder, builder.Capacity);
        return builder.ToString();
    }

    internal static void CapturePostSendEvidence(long windowHandle)
    {
        var trace = WhatsAppOperationTrace.Instance;
        trace.PostSendTitle = GetWindowTitle(windowHandle);

        try
        {
            trace.PostSendClipboard = Clipboard.GetText() ?? string.Empty;
        }
        catch
        {
            trace.PostSendClipboard = string.Empty;
        }

        var titleChanged = !string.IsNullOrWhiteSpace(trace.PreSendTitle) &&
                           !string.Equals(trace.PostSendTitle, trace.PreSendTitle, StringComparison.Ordinal);
        var clipboardEmpty = string.IsNullOrWhiteSpace(trace.PostSendClipboard);
        trace.SendEvidenceComplete = titleChanged || clipboardEmpty;
    }

    private static void ClickScreen(int x, int y)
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

    private static bool SendUnicodeText(string text)
    {
        var inputs = new List<WindowActionNativeMethods.INPUT>();
        foreach (var ch in text)
        {
            inputs.Add(CreateUnicodeKey(ch, keyUp: false));
            inputs.Add(CreateUnicodeKey(ch, keyUp: true));
        }

        return inputs.Count > 0 &&
               WindowActionNativeMethods.SendInput((uint)inputs.Count, inputs.ToArray(), Marshal.SizeOf<WindowActionNativeMethods.INPUT>()) > 0;
    }

    private static bool SendVirtualKey(ushort virtualKey)
    {
        var inputs = new[]
        {
            CreateVirtualKey(virtualKey, keyUp: false),
            CreateVirtualKey(virtualKey, keyUp: true)
        };
        return WindowActionNativeMethods.SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<WindowActionNativeMethods.INPUT>()) > 0;
    }

    private static void SendChord(ushort modifier, ushort key)
    {
        var inputs = new[]
        {
            CreateVirtualKey(modifier, keyUp: false),
            CreateVirtualKey(key, keyUp: false),
            CreateVirtualKey(key, keyUp: true),
            CreateVirtualKey(modifier, keyUp: true)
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

    private static WindowActionNativeMethods.INPUT CreateUnicodeKey(char ch, bool keyUp) => new()
    {
        Type = WindowActionNativeMethods.INPUT_KEYBOARD,
        Data = new WindowActionNativeMethods.InputUnion
        {
            Keyboard = new WindowActionNativeMethods.KEYBDINPUT
            {
                wScan = ch,
                dwFlags = keyUp
                    ? WindowActionNativeMethods.KEYEVENTF_UNICODE | WindowActionNativeMethods.KEYEVENTF_KEYUP
                    : WindowActionNativeMethods.KEYEVENTF_UNICODE
            }
        }
    };

    private static WindowActionNativeMethods.INPUT CreateVirtualKey(ushort virtualKey, bool keyUp) => new()
    {
        Type = WindowActionNativeMethods.INPUT_KEYBOARD,
        Data = new WindowActionNativeMethods.InputUnion
        {
            Keyboard = new WindowActionNativeMethods.KEYBDINPUT
            {
                wVk = virtualKey,
                dwFlags = keyUp ? WindowActionNativeMethods.KEYEVENTF_KEYUP : 0
            }
        }
    };
}
