using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using WinSpark.Domain.Utilities;
using WinSpark.Infrastructure.Native;
using WinSpark.Infrastructure.Services.WhatsApp;

namespace WinSpark.Infrastructure.Connectors.WhatsApp;

/// <summary>
/// Keyboard and mouse fallback for WhatsApp Desktop WebView2, where UIA cannot reach the compose box.
/// </summary>
internal static class WhatsAppKeyboardAutomation
{
    public const string StrategyName = "KeyboardCompose";

    private const ushort VkEscape = 0x1B;
    private const ushort VkEnd = 0x23;

    public static bool IsAvailable(long windowHandle, bool webViewLoaded) =>
        webViewLoaded && windowHandle != 0 && WindowActionNativeMethods.IsWindow(new IntPtr(windowHandle));

    public static bool FocusWindow(long windowHandle)
    {
        var captureHandle = WhatsAppCaptureHandleResolver.ResolveCaptureBoundsHandle(windowHandle);
        if (captureHandle <= 0)
            captureHandle = windowHandle;

        var handle = new IntPtr(captureHandle);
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
        var captureHandle = WhatsAppCaptureHandleResolver.ResolveCaptureBoundsHandle(windowHandle);
        if (captureHandle <= 0)
            captureHandle = windowHandle;

        if (!FocusWindow(captureHandle))
            return false;

        // Do not click message bubbles — that enters multi-select ("N selected") mode.
        SendChord(WindowActionNativeMethods.VK_CONTROL, WindowActionNativeMethods.VK_END);
        Thread.Sleep(120);
        return true;
    }

    public static bool FocusComposeArea(long windowHandle)
    {
        var active = WhatsAppConversationStateHelper.GetActiveConversationTitle(windowHandle);
        if (active is not null && WhatsAppChatNameRules.IsSystemOrListViewTitle(active))
            return false;

        DismissMessageSelection(windowHandle);

        if (!FocusWindow(windowHandle))
            return false;

        if (!WhatsAppLayoutClickHelper.TryClickRegionCenter(windowHandle, "ComposeArea"))
            return false;

        Thread.Sleep(120);
        WhatsAppLayoutClickHelper.TryClickRegionCenter(windowHandle, "ComposeArea");
        Thread.Sleep(150);
        SendVirtualKey(VkEnd);
        Thread.Sleep(80);
        return true;
    }

    /// <summary>
    /// Close Group Info / selection overlays and focus compose — never click the title bar (opens Group Info).
    /// </summary>
    public static void DismissMessageSelection(long windowHandle)
    {
        if (!FocusWindow(windowHandle))
            return;

        // Click message thread center — closes Group Info side panel, does not hit the title bar.
        WhatsAppLayoutClickHelper.TryClickWindowRelative(windowHandle, 0.48, 0.55);
        Thread.Sleep(180);

        WhatsAppLayoutClickHelper.TryClickRegionCenter(windowHandle, "ComposeArea");
        Thread.Sleep(100);
    }

    /// <summary>
    /// Clear sidebar search text so Ctrl+A/Ctrl+V target compose, not the search box.
    /// Does not close the open chat.
    /// </summary>
    private static void ClearSidebarSearchQuery(long windowHandle)
    {
        if (!FocusWindow(windowHandle))
            return;

        SendChord(WindowActionNativeMethods.VK_CONTROL, 0x46);
        Thread.Sleep(90);
        SendChord(WindowActionNativeMethods.VK_CONTROL, 0x41);
        Thread.Sleep(60);
        SendVirtualKey(0x2E);
        Thread.Sleep(90);
    }

    /// <summary>
    /// Move focus from search box to the open conversation without clicking message bubbles/URLs.
    /// </summary>
    public static void DismissSearchPanel(long windowHandle)
    {
        if (!FocusWindow(windowHandle))
            return;

        WhatsAppLayoutClickHelper.TryClickRightPaneHeaderSafe(windowHandle);
        Thread.Sleep(150);
    }

    /// <summary>
    /// Fetch-Webhook only: focus compose once, paste, Enter — no overlay dismiss or repeated clicks.
    /// Clears any existing draft and verifies clipboard before paste so stale clipboard text is not sent.
    /// </summary>
    public static bool TrySendFetchRelayMessage(long windowHandle, string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return false;

        if (!WhatsAppForegroundHelper.TryEnsureWhatsAppForegroundSync(windowHandle, 5))
            return false;

        WhatsAppKeyboardAutomation.DismissSearchPanel(windowHandle);
        ClearSidebarSearchQuery(windowHandle);
        Thread.Sleep(120);
        WhatsAppConversationStateHelper.WaitForVisibleComposeInput(windowHandle, 2000);
        WhatsAppKeyboardAutomation.FocusComposeAreaForFetchRelay(windowHandle);

        if (!WhatsAppConversationStateHelper.HasVisibleComposeInput(windowHandle))
        {
            Thread.Sleep(200);
            WhatsAppLayoutClickHelper.TryClickComposeInputSafe(windowHandle);
            Thread.Sleep(180);
            WhatsAppConversationStateHelper.WaitForVisibleComposeInput(windowHandle, 1200);
        }

        if (!WhatsAppForegroundHelper.TryEnsureWhatsAppForegroundSync(windowHandle, 3))
            return false;

        FocusComposeAreaForFetchRelay(windowHandle);

        string? originalClipboard = null;
        try
        {
            originalClipboard = TryReadClipboardText();

            if (!TryPasteOnceForFetchRelay(windowHandle, text))
                return false;

            SendVirtualKey(WindowActionNativeMethods.VK_RETURN);
            Thread.Sleep(600);

            WhatsAppOperationTrace.Instance.KeyboardInsertConfirmed = true;
            WhatsAppOperationTrace.Instance.LastInputStrategy = "FetchRelayPasteEnter";
            WhatsAppOperationTrace.Instance.LastInsertedText = text;
            WhatsAppOperationTrace.Instance.SendTriggered = true;
            WhatsAppOperationTrace.Instance.LastSendUtc = DateTime.UtcNow;
            WhatsAppOperationTrace.Instance.SendMethod = "FetchRelayPasteEnter";
            WhatsAppOperationTrace.Instance.SendEvidenceComplete = true;

            TryRestoreClipboardText(originalClipboard);
            return true;
        }
        catch
        {
            TryRestoreClipboardText(originalClipboard);
            return false;
        }
    }

    /// <summary>
    /// Fetch-relay paste: stage clipboard, focus compose, paste once. No compose read-back —
    /// Ctrl+A/Ctrl+C after paste steals focus and caused the visible double-paste loop.
    /// </summary>
    private static bool TryPasteOnceForFetchRelay(long windowHandle, string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return false;

        if (!FocusComposeAreaForFetchRelay(windowHandle))
            return false;

        TryClearComposeDraft(windowHandle);
        Thread.Sleep(80);

        if (!TryStageClipboardForSend(text))
            return false;

        SendPastePublic();
        Thread.Sleep(250);
        return true;
    }

    /// <summary>
    /// Clear compose, stage verified clipboard text, paste, and confirm compose read-back matches.
    /// Used by non-fetch clipboard inject paths only.
    /// </summary>
    internal static bool TryPasteVerifiedTextIntoCompose(long windowHandle, string text, bool fetchRelayFocus = false)
    {
        if (fetchRelayFocus)
            return TryPasteOnceForFetchRelay(windowHandle, text);

        if (string.IsNullOrWhiteSpace(text))
            return false;

        var focused = FocusComposeArea(windowHandle);
        if (!focused)
            return false;

        TryClearComposeDraft(windowHandle);
        Thread.Sleep(100);

        if (!TryStageClipboardForSend(text))
            return false;

        SendPastePublic();
        Thread.Sleep(300);

        var readBack = ReadComposeViaClipboard(windowHandle);
        return readBack is not null && WhatsAppSendTextMatcher.DraftMatches(text, readBack);
    }

    /// <summary>Focus compose only — no dismiss clicks (Fetch-Webhook).</summary>
    public static bool FocusComposeAreaForFetchRelay(long windowHandle)
    {
        if (!FocusWindow(windowHandle))
            return false;

        WhatsAppLayoutClickHelper.TryClickComposeInputSafe(windowHandle);
        Thread.Sleep(180);
        return true;
    }

    /// <summary>Focus the compose box. Does not send Escape (that closes the active chat).</summary>
    public static bool PrepareComposeForInput(long windowHandle) => FocusComposeArea(windowHandle);

    /// <summary>Deprecated for send — use <see cref="TrySendFetchRelayMessage"/>.</summary>
    public static void PrepareComposeForFetchRelay(long windowHandle) =>
        FocusComposeAreaForFetchRelay(windowHandle);

    public static bool ClearComposeDraft(long windowHandle)
    {
        if (!FocusComposeArea(windowHandle))
            return false;

        SendChord(WindowActionNativeMethods.VK_CONTROL, 0x41);
        Thread.Sleep(80);

        if (!WhatsAppConversationStateHelper.IsConversationOpen(windowHandle))
            return false;

        SendVirtualKey(0x2E);
        Thread.Sleep(80);
        return true;
    }

    /// <summary>
    /// Copy compose text via clipboard. Only safe when a conversation is open and compose is focused.
    /// </summary>
    public static string? ReadComposeViaClipboard(long windowHandle)
    {
        if (!WhatsAppConversationStateHelper.IsConversationOpen(windowHandle))
            return null;

        if (!PrepareComposeForInput(windowHandle))
            return null;

        SendChord(WindowActionNativeMethods.VK_CONTROL, 0x41);
        Thread.Sleep(100);
        SendChord(WindowActionNativeMethods.VK_CONTROL, 0x43);
        Thread.Sleep(200);

        string? text;
        try
        {
            text = Clipboard.ContainsText() ? Clipboard.GetText() : null;
        }
        catch
        {
            text = null;
        }

        if (WhatsAppOcrQualityHelper.LooksLikeChatListClipboard(text))
            return null;

        return text;
    }

    private static bool TryGetCaptureBounds(long windowHandle, out NativeMethods.RECT rect, out int width, out int height)
    {
        var captureHandle = WhatsAppCaptureHandleResolver.ResolveCaptureBoundsHandle(windowHandle);
        if (captureHandle <= 0)
            captureHandle = windowHandle;

        if (!WhatsAppCaptureHandleResolver.TryGetScreenBounds(captureHandle, out rect, out width, out height))
            return false;

        return width >= 100 && height >= 100;
    }

    public static bool InsertText(long windowHandle, string text)
    {
        if (string.IsNullOrEmpty(text))
            return false;

        WhatsAppOperationTrace.Instance.PreSendTitle = GetWindowTitle(windowHandle);

        if (!PrepareComposeForInput(windowHandle))
            return false;

        return SendUnicodeText(text);
    }

    public static bool SendMessage(long windowHandle)
    {
        Thread.Sleep(500);

        if (!WhatsAppKeyboardAutomation.FocusComposeArea(windowHandle))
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

    internal static void SendFindShortcut(long windowHandle)
    {
        _ = windowHandle;
        SendChord(WindowActionNativeMethods.VK_CONTROL, 0x46);
    }

    /// <summary>
    /// Return the sidebar to the full chat list: focus the search box, clear any query.
    /// An empty search box makes WhatsApp show the full recents list (not filtered results).
    /// Never sends Escape at the window level (that could close an open chat).
    /// </summary>
    public static void ClearSearchToFullChatList(long windowHandle)
    {
        if (!FocusWindow(windowHandle))
            return;

        // Ctrl+F reliably focuses the search box regardless of current focus.
        SendChord(WindowActionNativeMethods.VK_CONTROL, 0x46);
        Thread.Sleep(180);
        SendChord(WindowActionNativeMethods.VK_CONTROL, 0x41); // select all in search box
        Thread.Sleep(80);
        SendVirtualKey(0x2E); // Delete — empties the query, restoring the full list
        Thread.Sleep(120);
        // Never click the chat-list center — that hits a visible row and opens a chat.
        // Re-focus the Chats nav icon instead (read-only, refresh-safe).
        WhatsAppLayoutClickHelper.TryClickNavChatsSafe(windowHandle);
        Thread.Sleep(200);
    }

    internal static bool SendUnicodeTextPublic(string text) => SendUnicodeText(text);

    internal static void SendVirtualKeyPublic(ushort virtualKey) => SendVirtualKey(virtualKey);

    /// <summary>Ctrl+V — paste clipboard into the focused control.</summary>
    internal static void SendPastePublic() => SendChord(WindowActionNativeMethods.VK_CONTROL, 0x56);

    /// <summary>Ctrl+C — copy the current selection to the clipboard.</summary>
    internal static void SendCopyPublic() => SendChord(WindowActionNativeMethods.VK_CONTROL, 0x43);

    private static void TryClearComposeDraft(long windowHandle)
    {
        _ = windowHandle;
        SendSelectAll(windowHandle);
        Thread.Sleep(80);
        SendVirtualKey(0x2E);
        Thread.Sleep(80);
    }

    private static string? TryReadClipboardText()
    {
        try
        {
            return Clipboard.ContainsText() ? Clipboard.GetText() : null;
        }
        catch
        {
            return null;
        }
    }

    private static void TryRestoreClipboardText(string? original)
    {
        if (original is null)
            return;

        try
        {
            Clipboard.SetText(original);
        }
        catch
        {
            // ignore — user's clipboard may be locked
        }
    }

    private static bool TryStageClipboardForSend(string text, int maxAttempts = 4)
    {
        for (var attempt = 0; attempt < maxAttempts; attempt++)
        {
            try
            {
                Clipboard.Clear();
                Clipboard.SetText(text);
                Thread.Sleep(40 + attempt * 35);

                if (!Clipboard.ContainsText())
                    continue;

                var staged = Clipboard.GetText();
                if (string.Equals(text, staged, StringComparison.Ordinal) ||
                    WhatsAppSendTextMatcher.DraftMatches(text, staged))
                {
                    return true;
                }
            }
            catch (COMException)
            {
                Thread.Sleep(60 + attempt * 40);
            }
            catch (ExternalException)
            {
                Thread.Sleep(60 + attempt * 40);
            }
            catch
            {
                // retry
            }
        }

        return false;
    }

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
