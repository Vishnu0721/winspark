using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using WinSpark.Domain.Interfaces.Automation;
using WinSpark.Domain.Interfaces.Connectors;
using WinSpark.Domain.Models;
using WinSpark.Domain.Models.AI;
using WinSpark.Domain.Models.Connectors;
using WinSpark.Infrastructure.Connectors.WhatsApp;
using WinSpark.Infrastructure.Native;

namespace WinSpark.Infrastructure.Services.WhatsApp;

public sealed class WhatsAppSendPipelineExecutor
{
    private const ushort VkControl = 0x11;
    private const ushort VkA = 0x41;
    private const ushort VkV = 0x56;
    private const ushort VkDelete = 0x2E;
    private const ushort VkTab = 0x09;
    private const ushort VkSpace = 0x20;

    private readonly IAutomationThreadManager _staManager;
    private readonly WhatsAppComposeProbe _composeProbe;
    private readonly IMessageAppearanceDetector _appearanceDetector;
    private readonly IHybridVerificationService _hybridVerification;
    private readonly WhatsAppSendTraceStore _traceStore;

    public WhatsAppSendPipelineExecutor(
        IAutomationThreadManager staManager,
        WhatsAppComposeProbe composeProbe,
        IMessageAppearanceDetector appearanceDetector,
        IHybridVerificationService hybridVerification,
        WhatsAppSendTraceStore traceStore)
    {
        _staManager = staManager;
        _composeProbe = composeProbe;
        _appearanceDetector = appearanceDetector;
        _hybridVerification = hybridVerification;
        _traceStore = traceStore;
    }

    public WhatsAppSendTrace? LastTrace => _traceStore.LastTrace;

    public Task<WhatsAppSendPipelineResult> InsertDraftWithTraceAsync(
        WhatsAppConversationSession session,
        string text,
        CancellationToken cancellationToken) =>
        ExecuteAsync(session, text, sendEnter: false, verifyAppearance: false, cancellationToken);

    public Task<WhatsAppSendPipelineResult> SendWithTraceAsync(
        WhatsAppConversationSession session,
        string text,
        CancellationToken cancellationToken) =>
        ExecuteAsync(session, text, sendEnter: true, verifyAppearance: true, cancellationToken);

    private async Task<WhatsAppSendPipelineResult> ExecuteAsync(
        WhatsAppConversationSession session,
        string text,
        bool sendEnter,
        bool verifyAppearance,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(text))
            return FailTrace(session, text, WhatsAppSendFailureReason.EmptyText, "Empty draft text");

        if (session.WindowHandle <= 0)
            return FailTrace(session, text, WhatsAppSendFailureReason.InvalidWindow, "Invalid session window handle");

        var previousForeground = WhatsAppForegroundHelper.CaptureForegroundHandle();
        var traceBuilder = new SendTraceBuilder(session, text);
        try
        {
            return await ExecuteInnerAsync(session, text, sendEnter, verifyAppearance, traceBuilder, cancellationToken)
                .ConfigureAwait(false);
        }
        finally
        {
            WhatsAppForegroundHelper.TryRestoreForeground(previousForeground);
        }
    }

    private async Task<WhatsAppSendPipelineResult> ExecuteInnerAsync(
        WhatsAppConversationSession session,
        string text,
        bool sendEnter,
        bool verifyAppearance,
        SendTraceBuilder traceBuilder,
        CancellationToken cancellationToken)
    {
        var (focusOk, setFg, fgHandle) = await _staManager.InvokeAsync(
            () => WhatsAppSendFocusHelper.EnsureForeground(session.WindowHandle),
            cancellationToken).ConfigureAwait(false);

        traceBuilder.SetFocus(setFg, fgHandle, focusOk);
        if (!focusOk)
            return Complete(traceBuilder, WhatsAppSendFailureReason.WindowNotFocused, "WindowNotFocused — WhatsApp is not foreground");

        var composeBefore = await _composeProbe.ProbeAsync(session.WindowHandle, "before", cancellationToken).ConfigureAwait(false);
        traceBuilder.SetComposeBefore(composeBefore);
        if (!composeBefore.ComposeFound && string.IsNullOrWhiteSpace(composeBefore.OcrText))
        {
            return Complete(traceBuilder, WhatsAppSendFailureReason.ComposeNotFound,
                "ComposeNotFound — compose region not detected before insert");
        }

        var injection = await _staManager.InvokeAsync(
            () => InjectViaClipboard(session.WindowHandle, text),
            cancellationToken).ConfigureAwait(false);

        traceBuilder.SetInjection(injection.Success, injection.Strategy);
        if (!injection.Success)
            return Complete(traceBuilder, WhatsAppSendFailureReason.DraftNotInserted,
                "DraftNotInserted — clipboard paste did not complete");

        await Task.Delay(250, cancellationToken).ConfigureAwait(false);
        var composeAfterInsert = await _composeProbe.ProbeAsync(session.WindowHandle, "after-insert", cancellationToken).ConfigureAwait(false);
        var insertionMatch = WhatsAppSendTextMatcher.DraftMatches(text, composeAfterInsert.DetectedText) ||
                             WhatsAppSendTextMatcher.DraftMatches(text, composeAfterInsert.OcrText);
        traceBuilder.SetInsertionProof(text, composeAfterInsert, insertionMatch);

        if (!insertionMatch)
        {
            return Complete(traceBuilder, WhatsAppSendFailureReason.DraftMismatch,
                $"DraftMismatch — expected \"{Truncate(text, 40)}\" but compose shows \"{Truncate(composeAfterInsert.DetectedText, 40)}\"");
        }

        if (!sendEnter)
        {
            return CompleteSuccess(traceBuilder, draftInserted: true, enterDelivered: false, messageAppeared: false, verified: false,
                "Draft inserted and verified in compose area");
        }

        var (sendDelivered, sendStrategy, sendAt, composeAfterEnter, composeEmpty) =
            await TryDeliverSendAsync(session.WindowHandle, text, traceBuilder, cancellationToken).ConfigureAwait(false);

        traceBuilder.SetSendStrategy(sendStrategy, sendAt);
        traceBuilder.SetComposeAfterEnter(composeAfterEnter, composeEmpty);

        if (!sendDelivered || !composeEmpty)
            return Complete(traceBuilder, WhatsAppSendFailureReason.EnterIgnored,
                "EnterIgnored — compose still contains draft text after all send strategies");

        await _staManager.InvokeAsync(() =>
        {
            WhatsAppKeyboardAutomation.ScrollChatToBottom(session.WindowHandle);
            WhatsAppKeyboardAutomation.CapturePostSendEvidence(session.WindowHandle);
            if (composeEmpty && sendDelivered)
                WhatsAppOperationTrace.Instance.SendEvidenceComplete = true;
        }, cancellationToken).ConfigureAwait(false);

        var appearance = await WaitForMessageAppearanceAsync(session.ToWindowInfo(), text, cancellationToken)
            .ConfigureAwait(false);
        traceBuilder.SetMessageAppeared(appearance.Appeared, appearance.Confidence, appearance.MatchedText);

        var hybridVerified = false;
        var verifyDetail = string.Empty;
        if (verifyAppearance)
        {
            var beforeFingerprint = session.Fingerprint ?? WhatsAppOperationTrace.Instance.BeforeFingerprint;
            var verify = await _hybridVerification.VerifyAsync(
                session.ToWindowInfo(), text, beforeFingerprint, cancellationToken).ConfigureAwait(false);
            hybridVerified = verify.Verified;
            verifyDetail = verify.Reasoning;
            traceBuilder.SetVerification(true, hybridVerified, verifyDetail);
        }

        var messageAppeared = appearance.Appeared;
        var hasEvidence = messageAppeared || hybridVerified;
        if (!hasEvidence && composeEmpty && sendDelivered && WhatsAppOperationTrace.Instance.SendTriggered)
        {
            return CompleteSuccess(traceBuilder, true, sendDelivered, messageAppeared: false, verified: false,
                $"Sent via {sendStrategy} — compose cleared after send (OCR could not confirm bubble; check WhatsApp)");
        }

        if (!hasEvidence)
        {
            return Complete(traceBuilder, WhatsAppSendFailureReason.MessageNotAppeared,
                "MessageNotAppeared — no appearance or verification evidence after send");
        }

        var fullyVerified = messageAppeared && (hybridVerified || appearance.Confidence >= 0.5);
        return CompleteSuccess(traceBuilder, true, sendDelivered, messageAppeared, fullyVerified,
            fullyVerified
                ? $"Sent and verified via {sendStrategy} — {verifyDetail}"
                : $"Sent via {sendStrategy} — message appeared in chat");
    }

    private async Task<MessageAppearanceResult> WaitForMessageAppearanceAsync(
        WindowInfo window,
        string text,
        CancellationToken cancellationToken)
    {
        MessageAppearanceResult? best = null;
        int[] delaysMs = [400, 700, 1000, 1400, 1800];

        foreach (var delay in delaysMs)
        {
            await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
            await _staManager.InvokeAsync(
                () => WhatsAppKeyboardAutomation.ScrollChatToBottom(window.Handle),
                cancellationToken).ConfigureAwait(false);

            var result = await _appearanceDetector.DetectAsync(window, text, cancellationToken).ConfigureAwait(false);
            if (result.Appeared)
                return result;

            if (best is null || result.Confidence > best.Confidence)
                best = result;
        }

        return best ?? new MessageAppearanceResult();
    }

    private static (bool Success, string Strategy) InjectViaClipboard(long windowHandle, string text)
    {
        if (!WhatsAppKeyboardAutomation.FocusComposeArea(windowHandle))
            return (false, "ClipboardKeyboard");

        string? originalClipboard = null;
        try
        {
            if (Clipboard.ContainsText())
                originalClipboard = Clipboard.GetText();
        }
        catch { /* ignore */ }

        try
        {
            SendChord(VkControl, VkA);
            Thread.Sleep(60);
            SendVirtualKey(VkDelete);
            Thread.Sleep(60);
            Clipboard.SetText(text);
            Thread.Sleep(150);
            SendChord(VkControl, VkV);
            Thread.Sleep(300);

            WhatsAppOperationTrace.Instance.KeyboardInsertConfirmed = true;
            WhatsAppOperationTrace.Instance.LastInputStrategy = "ClipboardKeyboard";
            WhatsAppOperationTrace.Instance.LastInsertedText = text;

            return (true, "ClipboardKeyboard");
        }
        finally
        {
            try
            {
                if (originalClipboard is not null)
                    Clipboard.SetText(originalClipboard);
            }
            catch { /* ignore */ }
        }
    }

    private async Task<(
        bool Delivered,
        string Strategy,
        DateTime? SentAt,
        WhatsAppComposeProbe.ComposeProbeSnapshot ComposeAfter,
        bool ComposeEmpty)> TryDeliverSendAsync(
        long windowHandle,
        string draftText,
        SendTraceBuilder traceBuilder,
        CancellationToken cancellationToken)
    {
        var strategies = new (string Name, Func<long, (bool Ok, bool KeyDown, bool KeyUp, long Focused, string Class, DateTime SentAt)> Action)[]
        {
            ("Enter", TryEnterKey),
            ("SendInput-Enter", TrySendInputEnter),
            ("Ctrl+Enter", TryCtrlEnter),
            ("UIA-SendButton", TryUiaSendButton),
            ("Tab-Send-Space", TryTabSendSpace),
            ("OCR-SendButtonClick", TryOcrSendButtonClick)
        };

        WhatsAppComposeProbe.ComposeProbeSnapshot? lastCompose = null;
        foreach (var (name, action) in strategies)
        {
            await Task.Delay(120, cancellationToken).ConfigureAwait(false);
            var result = await _staManager.InvokeAsync(() => action(windowHandle), cancellationToken).ConfigureAwait(false);
            traceBuilder.SetEnter((result.KeyDown, result.KeyUp, result.Focused, result.Class, result.SentAt));

            if (!result.Ok)
                continue;

            await Task.Delay(750, cancellationToken).ConfigureAwait(false);
            var composeAfter = await _composeProbe.ProbeAsync(windowHandle, $"after-{name}", cancellationToken).ConfigureAwait(false);
            lastCompose = composeAfter;
            var cleared = WhatsAppSendTextMatcher.IsComposeEmpty(composeAfter.DetectedText, draftText) ||
                          WhatsAppSendTextMatcher.IsComposeEmpty(composeAfter.OcrText, draftText);
            if (cleared)
            {
                WhatsAppOperationTrace.Instance.SendTriggered = true;
                WhatsAppOperationTrace.Instance.LastSendUtc = result.SentAt;
                WhatsAppOperationTrace.Instance.SendMethod = name;
                WhatsAppOperationTrace.Instance.SendEvidenceComplete = true;
                return (true, name, result.SentAt, composeAfter, true);
            }
        }

        return (false, string.Empty, null, lastCompose ?? new WhatsAppComposeProbe.ComposeProbeSnapshot(), false);
    }

    private static (bool Ok, bool KeyDown, bool KeyUp, long Focused, string Class, DateTime SentAt) TryEnterKey(long windowHandle)
    {
        var enter = SendEnterKey(windowHandle);
        return (enter.KeyDownSent && enter.KeyUpSent, enter.KeyDownSent, enter.KeyUpSent, enter.FocusedHandle, enter.FocusedClass, enter.SentAtUtc);
    }

    private static (bool Ok, bool KeyDown, bool KeyUp, long Focused, string Class, DateTime SentAt) TrySendInputEnter(long windowHandle)
    {
        WhatsAppKeyboardAutomation.FocusComposeArea(windowHandle);
        Thread.Sleep(150);
        var (focusedHandle, focusedClass) = WhatsAppSendFocusHelper.GetFocusedControlInfo();
        var down = SendVirtualKey(WindowActionNativeMethods.VK_RETURN, keyUp: false);
        var up = SendVirtualKey(WindowActionNativeMethods.VK_RETURN, keyUp: true);
        var sentAt = DateTime.UtcNow;
        return (down && up, down, up, focusedHandle, focusedClass, sentAt);
    }

    private static (bool Ok, bool KeyDown, bool KeyUp, long Focused, string Class, DateTime SentAt) TryCtrlEnter(long windowHandle)
    {
        WhatsAppKeyboardAutomation.FocusComposeArea(windowHandle);
        Thread.Sleep(150);
        var (focusedHandle, focusedClass) = WhatsAppSendFocusHelper.GetFocusedControlInfo();
        SendChord(VkControl, WindowActionNativeMethods.VK_RETURN);
        return (true, true, true, focusedHandle, focusedClass, DateTime.UtcNow);
    }

    private static (bool Ok, bool KeyDown, bool KeyUp, long Focused, string Class, DateTime SentAt) TryUiaSendButton(long windowHandle)
    {
        WhatsAppKeyboardAutomation.FocusWindow(windowHandle);
        var root = AutomationElement.FromHandle(new IntPtr(windowHandle));
        if (root is null)
            return (false, false, false, 0, string.Empty, default);

        var ok = WhatsAppUiAutomation.InvokeSend(root);
        var (focusedHandle, focusedClass) = WhatsAppSendFocusHelper.GetFocusedControlInfo();
        return (ok, ok, ok, focusedHandle, focusedClass, DateTime.UtcNow);
    }

    private static (bool Ok, bool KeyDown, bool KeyUp, long Focused, string Class, DateTime SentAt) TryTabSendSpace(long windowHandle)
    {
        WhatsAppKeyboardAutomation.FocusComposeArea(windowHandle);
        Thread.Sleep(150);
        for (var i = 0; i < 4; i++)
            SendVirtualKey(VkTab);
        Thread.Sleep(80);
        var spaceDown = SendVirtualKey(VkSpace, keyUp: false);
        var spaceUp = SendVirtualKey(VkSpace, keyUp: true);
        var (focusedHandle, focusedClass) = WhatsAppSendFocusHelper.GetFocusedControlInfo();
        return (spaceDown && spaceUp, spaceDown, spaceUp, focusedHandle, focusedClass, DateTime.UtcNow);
    }

    private static (bool Ok, bool KeyDown, bool KeyUp, long Focused, string Class, DateTime SentAt) TryOcrSendButtonClick(long windowHandle)
    {
        if (!NativeMethods.GetWindowRect(new IntPtr(windowHandle), out var rect))
            return (false, false, false, 0, string.Empty, default);

        var width = rect.Right - rect.Left;
        var height = rect.Bottom - rect.Top;
        var x = rect.Left + width * 95 / 100;
        var y = rect.Top + height * 92 / 100;
        ClickScreen(x, y);
        var (focusedHandle, focusedClass) = WhatsAppSendFocusHelper.GetFocusedControlInfo();
        return (true, true, true, focusedHandle, focusedClass, DateTime.UtcNow);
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

    private static (bool KeyDownSent, bool KeyUpSent, long FocusedHandle, string FocusedClass, DateTime SentAtUtc) SendEnterKey(long windowHandle)
    {
        WhatsAppKeyboardAutomation.FocusComposeArea(windowHandle);
        Thread.Sleep(200);

        var (focusedHandle, focusedClass) = WhatsAppSendFocusHelper.GetFocusedControlInfo();
        var keyDown = SendVirtualKey(WindowActionNativeMethods.VK_RETURN, keyUp: false);
        var keyUp = SendVirtualKey(WindowActionNativeMethods.VK_RETURN, keyUp: true);
        var sentAt = DateTime.UtcNow;

        WhatsAppOperationTrace.Instance.SendTriggered = true;
        WhatsAppOperationTrace.Instance.LastSendUtc = sentAt;
        WhatsAppOperationTrace.Instance.SendMethod = "KeyboardEnter";
        WhatsAppOperationTrace.Instance.SendEvidenceComplete = true;

        return (keyDown, keyUp, focusedHandle, focusedClass, sentAt);
    }

    private WhatsAppSendPipelineResult Complete(
        SendTraceBuilder builder,
        WhatsAppSendFailureReason reason,
        string status)
    {
        var trace = builder.Build(reason, success: false);
        _traceStore.Set(trace);
        return new WhatsAppSendPipelineResult
        {
            Sent = false,
            Verified = false,
            DraftInserted = builder.DraftInserted,
            EnterDelivered = builder.EnterDelivered,
            MessageAppeared = builder.MessageAppeared,
            FailureReason = reason,
            Status = status,
            Trace = trace
        };
    }

    private WhatsAppSendPipelineResult CompleteSuccess(
        SendTraceBuilder builder,
        bool draftInserted,
        bool enterDelivered,
        bool messageAppeared,
        bool verified,
        string status)
    {
        var trace = builder.Build(WhatsAppSendFailureReason.None, success: true);
        _traceStore.Set(trace);
        return new WhatsAppSendPipelineResult
        {
            Sent = enterDelivered || draftInserted,
            Verified = verified,
            DraftInserted = draftInserted,
            EnterDelivered = enterDelivered,
            MessageAppeared = messageAppeared,
            FailureReason = WhatsAppSendFailureReason.None,
            Status = status,
            Trace = trace
        };
    }

    private WhatsAppSendPipelineResult FailTrace(
        WhatsAppConversationSession session,
        string text,
        WhatsAppSendFailureReason reason,
        string status)
    {
        var trace = new WhatsAppSendTrace
        {
            ChatId = session.ChatId,
            WindowHandle = session.WindowHandle,
            ProcessId = session.ProcessId,
            MessageLength = text.Length,
            ExpectedDraft = text,
            FailureReason = reason,
            IsSuccess = false
        };
        _traceStore.Set(trace);
        return new WhatsAppSendPipelineResult
        {
            FailureReason = reason,
            Status = status,
            Trace = trace
        };
    }

    private static void SendChord(ushort modifier, ushort key)
    {
        SendVirtualKey(modifier, keyUp: false);
        SendVirtualKey(key, keyUp: false);
        SendVirtualKey(key, keyUp: true);
        SendVirtualKey(modifier, keyUp: true);
    }

    private static bool SendVirtualKey(ushort virtualKey, bool keyUp = true)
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
                        wVk = virtualKey,
                        dwFlags = keyUp ? WindowActionNativeMethods.KEYEVENTF_KEYUP : 0
                    }
                }
            }
        };
        return WindowActionNativeMethods.SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<WindowActionNativeMethods.INPUT>()) > 0;
    }

    private static string Truncate(string s, int max) =>
        s.Length <= max ? s : s[..max] + "...";

    private sealed class SendTraceBuilder
    {
        private readonly WhatsAppConversationSession _session;
        private readonly string _text;
        private bool _setFg;
        private long _fgHandle;
        private bool _focusOk;
        private WhatsAppComposeProbe.ComposeProbeSnapshot? _composeBefore;
        private bool _injectionSuccess;
        private string _injectionStrategy = string.Empty;
        private string _detectedAfterInsert = string.Empty;
        private bool _insertionMatch;
        private string? _afterInsertImage;
        private bool _enterDown;
        private bool _enterUp;
        private long _focusedHandle;
        private string _focusedClass = string.Empty;
        private DateTime? _enterAt;
        private string _composeAfterEnter = string.Empty;
        private bool _composeEmptyAfterEnter;
        private string? _afterEnterImage;
        private bool _messageAppeared;
        private bool _verifyAttempted;
        private bool _verifySuccess;
        private string _verifyDetail = string.Empty;
        private string _sendStrategy = string.Empty;
        private DateTime? _sendStrategyAt;

        public bool DraftInserted { get; private set; }
        public bool EnterDelivered { get; private set; }
        public bool MessageAppeared { get; private set; }

        public SendTraceBuilder(WhatsAppConversationSession session, string text)
        {
            _session = session;
            _text = text;
        }

        public void SetFocus(bool setFg, long fgHandle, bool focusOk)
        {
            _setFg = setFg;
            _fgHandle = fgHandle;
            _focusOk = focusOk;
        }

        public void SetComposeBefore(WhatsAppComposeProbe.ComposeProbeSnapshot snap) => _composeBefore = snap;

        public void SetInjection(bool success, string strategy)
        {
            _injectionSuccess = success;
            _injectionStrategy = strategy;
        }

        public void SetInsertionProof(string expected, WhatsAppComposeProbe.ComposeProbeSnapshot snap, bool match)
        {
            _detectedAfterInsert = snap.DetectedText;
            _insertionMatch = match;
            _afterInsertImage = snap.ImagePath;
            DraftInserted = match;
        }

        public void SetEnter((bool KeyDownSent, bool KeyUpSent, long FocusedHandle, string FocusedClass, DateTime SentAtUtc) enter)
        {
            _enterDown = enter.KeyDownSent;
            _enterUp = enter.KeyUpSent;
            _focusedHandle = enter.FocusedHandle;
            _focusedClass = enter.FocusedClass;
            _enterAt = enter.SentAtUtc;
            EnterDelivered = enter.KeyDownSent && enter.KeyUpSent;
        }

        public void SetComposeAfterEnter(WhatsAppComposeProbe.ComposeProbeSnapshot snap, bool empty)
        {
            _composeAfterEnter = snap.DetectedText;
            _composeEmptyAfterEnter = empty;
            _afterEnterImage = snap.ImagePath;
        }

        public void SetMessageAppeared(bool appeared, double confidence, string? matched)
        {
            _messageAppeared = appeared;
            MessageAppeared = appeared;
            _verifyDetail = matched is not null ? $"appearance confidence={confidence:F0} matched=\"{matched}\"" : $"appearance confidence={confidence:F0}";
        }

        public void SetVerification(bool attempted, bool success, string detail)
        {
            _verifyAttempted = attempted;
            _verifySuccess = success;
            _verifyDetail = detail;
        }

        public void SetSendStrategy(string strategy, DateTime? sentAt)
        {
            _sendStrategy = strategy;
            _sendStrategyAt = sentAt;
        }

        public WhatsAppSendTrace Build(WhatsAppSendFailureReason reason, bool success) =>
            new()
            {
                ChatId = _session.ChatId,
                WindowHandle = _session.WindowHandle,
                ProcessId = _session.ProcessId,
                MessageLength = _text.Length,
                FocusAttempted = true,
                SetForegroundWindowResult = _setFg,
                ForegroundWindowHandle = _fgHandle,
                FocusSuccess = _focusOk,
                ComposeDetected = _composeBefore?.ComposeFound ?? false,
                ComposeDetectionMethod = _composeBefore?.DetectionMethod ?? string.Empty,
                ComposeBeforeImagePath = _composeBefore?.ImagePath,
                ComposeBeforeOcr = _composeBefore?.OcrText ?? string.Empty,
                InjectionStrategy = _injectionStrategy,
                InjectionAttempted = true,
                InjectionSuccess = _injectionSuccess,
                ExpectedDraft = _text,
                DetectedComposeAfterInsert = _detectedAfterInsert,
                InsertionMatch = _insertionMatch,
                ComposeAfterInsertImagePath = _afterInsertImage,
                KeyboardStrategy = string.IsNullOrWhiteSpace(_sendStrategy) ? "SendInput-VK_RETURN" : _sendStrategy,
                SendStrategyUsed = _sendStrategy,
                SendStrategyAtUtc = _sendStrategyAt,
                FocusedControlHandle = _focusedHandle,
                FocusedControlClass = _focusedClass,
                EnterKeyDownSent = _enterDown,
                EnterKeyUpSent = _enterUp,
                EnterSentAtUtc = _enterAt,
                ComposeAfterEnter = _composeAfterEnter,
                ComposeEmptyAfterEnter = _composeEmptyAfterEnter,
                ComposeAfterEnterImagePath = _afterEnterImage,
                MessageAppeared = _messageAppeared,
                VerificationAttempted = _verifyAttempted,
                VerificationSuccess = _verifySuccess,
                VerificationDetail = _verifyDetail,
                FailureReason = reason,
                IsSuccess = success
            };
    }
}
