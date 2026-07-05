using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using WinSpark.Domain.Interfaces.Automation;
using WinSpark.Domain.Interfaces.Connectors;
using WinSpark.Domain.Models;
using WinSpark.Domain.Models.AI;
using WinSpark.Domain.Models.Connectors;
using WinSpark.Domain.Utilities;
using WinSpark.Infrastructure.Connectors.WhatsApp;
using WinSpark.Infrastructure.Native;
using WinSpark.Infrastructure.Services.WhatsApp;

namespace WinSpark.Infrastructure.Services.WhatsApp;

public sealed class WhatsAppSendPipelineExecutor
{
    private const ushort VkControl = 0x11;
    private const ushort VkA = 0x41;
    private const ushort VkC = 0x43;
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
        ExecuteAsync(session, text, sendEnter: false, verifyAppearance: false, fastSend: false, strictMessageEvidence: false, cancellationToken);

    public Task<WhatsAppSendPipelineResult> SendWithTraceAsync(
        WhatsAppConversationSession session,
        string text,
        CancellationToken cancellationToken) =>
        ExecuteAsync(session, text, sendEnter: true, verifyAppearance: false, fastSend: true, strictMessageEvidence: false, cancellationToken);

    public Task<WhatsAppSendPipelineResult> SendForFetchRelayHeldForegroundAsync(
        WhatsAppConversationSession session,
        string text,
        CancellationToken cancellationToken) =>
        ExecuteFetchRelayHeldAsync(session, text, cancellationToken);

    private async Task<WhatsAppSendPipelineResult> ExecuteFetchRelayHeldAsync(
        WhatsAppConversationSession session,
        string text,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(text))
            return FailTrace(session, text, WhatsAppSendFailureReason.EmptyText, "Empty draft text");

        if (session.WindowHandle <= 0)
            return FailTrace(session, text, WhatsAppSendFailureReason.InvalidWindow, "Invalid session window handle");

        var captureHandle = WhatsAppCaptureHandleResolver.ResolveCaptureBoundsHandle(session.WindowHandle);
        if (captureHandle <= 0)
            captureHandle = session.WindowHandle;

        if (!await WhatsAppForegroundHelper.EnsureWhatsAppForegroundAsync(
                captureHandle, cancellationToken, maxAttempts: 5, settleDelayMs: 200).ConfigureAwait(false))
        {
            return FailTrace(session, text, WhatsAppSendFailureReason.WindowNotFocused,
                "WindowNotFocused — could not keep WhatsApp foreground before paste");
        }

        await Task.Delay(400, cancellationToken).ConfigureAwait(false);

        var traceBuilder = new SendTraceBuilder(session, text);
        return await ExecuteFetchRelayFastSendAsync(captureHandle, text, traceBuilder, cancellationToken)
            .ConfigureAwait(false);
    }

    public Task<WhatsAppSendPipelineResult> SendForFetchRelayAsync(
        WhatsAppConversationSession session,
        string text,
        CancellationToken cancellationToken) =>
        ExecuteAsync(
            session,
            text,
            sendEnter: true,
            verifyAppearance: false,
            fastSend: true,
            strictMessageEvidence: false,
            cancellationToken: cancellationToken,
            suppressForegroundRestore: true);

    private async Task<WhatsAppSendPipelineResult> ExecuteAsync(
        WhatsAppConversationSession session,
        string text,
        bool sendEnter,
        bool verifyAppearance,
        bool fastSend,
        bool strictMessageEvidence,
        CancellationToken cancellationToken,
        bool suppressForegroundRestore = false)
    {
        if (string.IsNullOrWhiteSpace(text))
            return FailTrace(session, text, WhatsAppSendFailureReason.EmptyText, "Empty draft text");

        if (session.WindowHandle <= 0)
            return FailTrace(session, text, WhatsAppSendFailureReason.InvalidWindow, "Invalid session window handle");

        var captureHandle = WhatsAppCaptureHandleResolver.ResolveCaptureBoundsHandle(session.WindowHandle);
        if (captureHandle <= 0)
            captureHandle = session.WindowHandle;

        var previousForeground = WhatsAppForegroundHelper.CaptureForegroundHandle();
        var winSparkHandle = WhatsAppForegroundHelper.CaptureWinSparkRestoreHandle();
        var traceBuilder = new SendTraceBuilder(session, text);
        try
        {
            return await ExecuteInnerAsync(
                    session, text, sendEnter, verifyAppearance, fastSend, strictMessageEvidence,
                    captureHandle, traceBuilder, previousForeground, winSparkHandle, cancellationToken)
                .ConfigureAwait(false);
        }
        finally
        {
            if (!suppressForegroundRestore)
                WhatsAppForegroundHelper.TryRestoreWinSpark(winSparkHandle, previousForeground);
        }
    }

    private async Task<WhatsAppSendPipelineResult> ExecuteInnerAsync(
        WhatsAppConversationSession session,
        string text,
        bool sendEnter,
        bool verifyAppearance,
        bool fastSend,
        bool strictMessageEvidence,
        long captureHandle,
        SendTraceBuilder traceBuilder,
        long previousForeground,
        long winSparkHandle,
        CancellationToken cancellationToken)
    {
        var isFetchRelay = string.Equals(session.CaptureSource, "Fetch-Webhook", StringComparison.OrdinalIgnoreCase);

        var (focusOk, setFg, fgHandle) = await WhatsAppSendFocusHelper.EnsureForegroundAsync(
                captureHandle, cancellationToken, fast: fastSend && !isFetchRelay)
            .ConfigureAwait(false);

        if (!focusOk && isFetchRelay)
        {
            await WhatsAppForegroundHelper.EnsureWhatsAppForegroundAsync(
                    captureHandle, cancellationToken, maxAttempts: 5, settleDelayMs: 150)
                .ConfigureAwait(false);
            var fg = NativeMethods.GetForegroundWindow();
            focusOk = !WhatsAppForegroundHelper.IsWinSparkForeground(fg);
            fgHandle = fg.ToInt64();
            setFg = focusOk;
        }

        traceBuilder.SetFocus(setFg, fgHandle, focusOk);
        if (!focusOk)
            return Complete(traceBuilder, WhatsAppSendFailureReason.WindowNotFocused, "WindowNotFocused — WhatsApp is not foreground");
        if (!isFetchRelay && !WhatsAppConversationStateHelper.IsConversationOpen(captureHandle))
        {
            return Complete(traceBuilder, WhatsAppSendFailureReason.ComposeNotFound,
                "NoChatOpen — open the WhatsApp conversation first, then send the reply");
        }

        if (!isFetchRelay &&
            !string.IsNullOrWhiteSpace(session.ChatName) &&
            !WhatsAppConversationStateHelper.IsSendableConversationOpen(captureHandle, session.ChatName))
        {
            var active = WhatsAppConversationStateHelper.GetActiveConversationTitle(captureHandle) ?? "unknown";
            return Complete(traceBuilder, WhatsAppSendFailureReason.ComposeNotFound,
                $"WrongChatOpen — active '{active}', expected '{session.ChatName}'");
        }

        if (fastSend && sendEnter && isFetchRelay)
            return await ExecuteFetchRelayFastSendAsync(
                    captureHandle, text, traceBuilder, cancellationToken)
                .ConfigureAwait(false);

        if (fastSend && sendEnter)
            return await ExecuteFastSendAsync(
                    captureHandle, text, traceBuilder, previousForeground, winSparkHandle, session, cancellationToken)
                .ConfigureAwait(false);

        var composeBefore = await _composeProbe.ProbeAsync(captureHandle, "before", cancellationToken).ConfigureAwait(false);
        traceBuilder.SetComposeBefore(composeBefore);
        if (!composeBefore.HasReadableComposeTarget)
        {
            return Complete(traceBuilder, WhatsAppSendFailureReason.ComposeNotFound,
                "ComposeNotFound — compose region not detected before insert");
        }

        var injection = await _staManager.InvokeAsync(
            () => InjectViaClipboard(captureHandle, text),
            cancellationToken).ConfigureAwait(false);

        traceBuilder.SetInjection(injection.Success, injection.Strategy, injection.ClipboardVerified, injection.ClipboardReadBack);
        if (!injection.Success)
            return Complete(traceBuilder, WhatsAppSendFailureReason.DraftNotInserted,
                "DraftNotInserted — clipboard paste did not complete");

        await Task.Delay(350, cancellationToken).ConfigureAwait(false);
        var composeAfterInsert = await ProbeComposeAfterInsertAsync(captureHandle, text, cancellationToken)
            .ConfigureAwait(false);

        string? clipboardReadBack = injection.ClipboardReadBack;

        var insertionMatch = injection.ClipboardVerified ||
                             WhatsAppSendTextMatcher.DraftVerified(text, composeAfterInsert, clipboardReadBack) ||
                             (injection.Success && WhatsAppSendTextMatcher.IsComposeProbeUnreadable(composeAfterInsert));

        traceBuilder.SetInsertionProof(text, composeAfterInsert, insertionMatch, clipboardReadBack);

        if (!insertionMatch)
        {
            return Complete(traceBuilder, WhatsAppSendFailureReason.DraftMismatch,
                $"DraftMismatch — expected \"{Truncate(text, 40)}\" but compose shows \"{Truncate(composeAfterInsert.DetectedText, 40)}\" " +
                $"(method={composeAfterInsert.DetectionMethod}, ocr=\"{Truncate(composeAfterInsert.OcrText, 40)}\", uia=\"{Truncate(composeAfterInsert.UiaText, 40)}\", " +
                $"clipboard=\"{Truncate(clipboardReadBack ?? string.Empty, 40)}\")");
        }

        if (!sendEnter)
        {
            return CompleteSuccess(traceBuilder, draftInserted: true, enterDelivered: false, messageAppeared: false, verified: false,
                "Draft inserted and verified in compose area");
        }

        var (sendDelivered, sendStrategy, sendAt, composeAfterEnter, composeEmpty) =
            await TryDeliverSendAsync(
                captureHandle,
                text,
                traceBuilder,
                cancellationToken,
                strictMessageEvidence).ConfigureAwait(false);

        traceBuilder.SetSendStrategy(sendStrategy, sendAt);
        traceBuilder.SetComposeAfterEnter(composeAfterEnter, composeEmpty);

        if (!sendDelivered || !composeEmpty)
            return Complete(traceBuilder, WhatsAppSendFailureReason.EnterIgnored,
                "EnterIgnored — compose still contains draft text after all send strategies");

        await _staManager.InvokeAsync(() =>
        {
            WhatsAppKeyboardAutomation.ScrollChatToBottom(captureHandle);
            WhatsAppKeyboardAutomation.CapturePostSendEvidence(captureHandle);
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
        if (!hasEvidence && composeEmpty && sendDelivered && WhatsAppOperationTrace.Instance.SendTriggered && !strictMessageEvidence)
        {
            return CompleteSuccess(traceBuilder, true, sendDelivered, messageAppeared: false, verified: false,
                $"Sent via {sendStrategy} — compose cleared after send (OCR could not confirm bubble; check WhatsApp)");
        }

        if (!hasEvidence)
        {
            return Complete(traceBuilder, WhatsAppSendFailureReason.MessageNotAppeared,
                strictMessageEvidence
                    ? "MessageNotAppeared — OCR could not confirm the message in the chat"
                    : "MessageNotAppeared — no appearance or verification evidence after send");
        }

        var fullyVerified = messageAppeared && (hybridVerified || appearance.Confidence >= 0.5);
        return CompleteSuccess(traceBuilder, true, sendDelivered, messageAppeared, fullyVerified,
            fullyVerified
                ? $"Sent and verified via {sendStrategy} — {verifyDetail}"
                : $"Sent via {sendStrategy} — message appeared in chat");
    }

    private async Task<WhatsAppSendPipelineResult> ExecuteFetchRelayFastSendAsync(
        long captureHandle,
        string text,
        SendTraceBuilder traceBuilder,
        CancellationToken cancellationToken)
    {
        traceBuilder.SetComposeBefore(new WhatsAppComposeProbe.ComposeProbeSnapshot
        {
            HasReadableComposeTarget = true,
            DetectionMethod = "FetchRelay-MinimalPasteEnter"
        });

        var sent = await _staManager.InvokeAsync(
                () => WhatsAppKeyboardAutomation.TrySendFetchRelayMessage(captureHandle, text),
                cancellationToken)
            .ConfigureAwait(false);

        traceBuilder.SetInjection(sent, "FetchRelayPasteEnter", false, null);
        traceBuilder.SetInsertionProof(
            text,
            new WhatsAppComposeProbe.ComposeProbeSnapshot { DetectionMethod = "FetchRelay-TrustPaste" },
            sent,
            null);
        traceBuilder.SetEnter((sent, sent, 0L, string.Empty, sent ? DateTime.UtcNow : default));
        traceBuilder.SetSendStrategy("FetchRelayPasteEnter", sent ? DateTime.UtcNow : null);

        if (!sent)
        {
            return Complete(traceBuilder, WhatsAppSendFailureReason.DraftNotInserted,
                "DraftNotInserted — could not paste into WhatsApp compose (check WhatsApp is foreground)");
        }

        await Task.Delay(500, cancellationToken).ConfigureAwait(false);

        return CompleteSuccess(
            traceBuilder,
            draftInserted: true,
            enterDelivered: true,
            messageAppeared: false,
            verified: false,
            "Sent via FetchRelay paste+Enter");
    }

    private async Task<WhatsAppSendPipelineResult> ExecuteFastSendAsync(
        long captureHandle,
        string text,
        SendTraceBuilder traceBuilder,
        long previousForeground,
        long winSparkHandle,
        WhatsAppConversationSession session,
        CancellationToken cancellationToken)
    {
        var isFetchRelay = string.Equals(session.CaptureSource, "Fetch-Webhook", StringComparison.OrdinalIgnoreCase);

        traceBuilder.SetComposeBefore(new WhatsAppComposeProbe.ComposeProbeSnapshot
        {
            HasReadableComposeTarget = true,
            DetectionMethod = isFetchRelay ? "FastPath-FetchRelay" : "FastPath-ConversationOpen"
        });

        if (isFetchRelay)
        {
            await _staManager.InvokeAsync(
                    () => WhatsAppKeyboardAutomation.PrepareComposeForFetchRelay(captureHandle),
                    cancellationToken)
                .ConfigureAwait(false);
        }

        var injection = await _staManager.InvokeAsync(
            () => InjectViaClipboard(captureHandle, text),
            cancellationToken).ConfigureAwait(false);

        traceBuilder.SetInjection(injection.Success, injection.Strategy, injection.ClipboardVerified, injection.ClipboardReadBack);
        if (!injection.Success)
            return Complete(traceBuilder, WhatsAppSendFailureReason.DraftNotInserted,
                "DraftNotInserted — clipboard paste did not complete");

        traceBuilder.SetInsertionProof(
            text,
            new WhatsAppComposeProbe.ComposeProbeSnapshot { DetectionMethod = "FastPath-TrustPaste" },
            match: true,
            clipboardReadBack: null);

        var sendResult = await _staManager.InvokeAsync(() =>
        {
            if (!WhatsAppKeyboardAutomation.FocusComposeArea(captureHandle))
                return (false, false, false, 0L, string.Empty, default);

            var enter = SendEnterKey(captureHandle);
            return (enter.KeyDownSent && enter.KeyUpSent, enter.KeyDownSent, enter.KeyUpSent,
                enter.FocusedHandle, enter.FocusedClass, enter.SentAtUtc);
        }, cancellationToken).ConfigureAwait(false);

        traceBuilder.SetEnter((sendResult.Item2, sendResult.Item3, sendResult.Item4, sendResult.Item5, sendResult.Item6));

        if (!sendResult.Item1)
            return Complete(traceBuilder, WhatsAppSendFailureReason.EnterIgnored,
                "EnterIgnored — could not deliver send key to WhatsApp compose");

        var (composeEmpty, composeAfter, appearance) = await FastVerifyAfterSendAsync(
                captureHandle, session, text, cancellationToken)
            .ConfigureAwait(false);
        traceBuilder.SetComposeAfterEnter(composeAfter, composeEmpty);
        traceBuilder.SetMessageAppeared(appearance.Appeared, appearance.Confidence, appearance.MatchedText);

        WhatsAppOperationTrace.Instance.SendTriggered = true;
        WhatsAppOperationTrace.Instance.LastSendUtc = sendResult.Item6;
        WhatsAppOperationTrace.Instance.SendMethod = "FastEnter";
        WhatsAppOperationTrace.Instance.MessageAppearanceVisible = appearance.Appeared;

        var draftStillInCompose = DraftStillInComposeUia(text, composeAfter);
        var verified = composeEmpty || appearance.Appeared ||
                       (sendResult.Item1 && !draftStillInCompose);
        WhatsAppOperationTrace.Instance.SendEvidenceComplete = verified;

        traceBuilder.SetSendStrategy("FastEnter", sendResult.Item6);

        WhatsAppForegroundHelper.TryRestoreWinSpark(winSparkHandle, previousForeground);

        var status = appearance.Appeared
            ? "Sent and verified via FastEnter — message appeared in chat"
            : composeEmpty
                ? "Sent and verified via FastEnter — compose cleared after send"
                : verified
                    ? "Sent and verified via FastEnter — draft left compose area"
                    : "Sent via FastEnter — could not confirm delivery";

        return CompleteSuccess(traceBuilder, draftInserted: true, enterDelivered: true,
            messageAppeared: appearance.Appeared, verified: verified, status);
    }

    private async Task<(bool ComposeEmpty, WhatsAppComposeProbe.ComposeProbeSnapshot ComposeAfter, MessageAppearanceResult Appearance)>
        FastVerifyAfterSendAsync(
            long captureHandle,
            WhatsAppConversationSession session,
            string text,
            CancellationToken cancellationToken)
    {
        WhatsAppComposeProbe.ComposeProbeSnapshot composeAfter =
            new() { DetectionMethod = "FastPath-None" };
        var composeEmpty = false;

        foreach (var delayMs in new[] { 250, 500, 900 })
        {
            await Task.Delay(delayMs, cancellationToken).ConfigureAwait(false);
            var snap = await _composeProbe.ProbeAsync(captureHandle, "fast-after-send", cancellationToken)
                .ConfigureAwait(false);
            composeAfter = snap;
            if (IsComposeEmptyAfterSend(snap, text))
            {
                composeEmpty = true;
                break;
            }
        }

        MessageAppearanceResult appearance = new();
        foreach (var delayMs in new[] { 150, 400 })
        {
            await Task.Delay(delayMs, cancellationToken).ConfigureAwait(false);
            await _staManager.InvokeAsync(
                () => WhatsAppKeyboardAutomation.ScrollChatToBottom(captureHandle),
                cancellationToken).ConfigureAwait(false);

            var attempt = await _appearanceDetector
                .DetectAsync(session.ToWindowInfo(), PickAppearanceProbeText(text), cancellationToken)
                .ConfigureAwait(false);
            if (attempt.Appeared || attempt.Confidence > appearance.Confidence)
                appearance = attempt;
            if (attempt.Appeared)
                break;
        }

        return (composeEmpty, composeAfter, appearance);
    }

    private static bool DraftStillInComposeUia(string sentText, WhatsAppComposeProbe.ComposeProbeSnapshot composeAfter) =>
        !string.IsNullOrWhiteSpace(composeAfter.UiaText) &&
        WhatsAppSendTextMatcher.DraftMatches(sentText, composeAfter.UiaText);

    private static bool StillContainsSentDraft(string sentText, WhatsAppComposeProbe.ComposeProbeSnapshot composeAfter) =>
        WhatsAppSendTextMatcher.DraftMatches(sentText, composeAfter.DetectedText) ||
        WhatsAppSendTextMatcher.DraftMatches(sentText, composeAfter.UiaText) ||
        (!string.IsNullOrWhiteSpace(composeAfter.OcrText) &&
         WhatsAppOcrQualityHelper.DraftTextPresent(composeAfter.OcrText, sentText) &&
         !WhatsAppOcrQualityHelper.HasComposePlaceholder(composeAfter.OcrText));

    private static bool IsComposeEmptyAfterSend(
        WhatsAppComposeProbe.ComposeProbeSnapshot composeAfter,
        string sentText)
    {
        var detected = composeAfter.DetectedText?.Trim() ?? string.Empty;
        var uia = composeAfter.UiaText?.Trim() ?? string.Empty;
        var ocr = composeAfter.OcrText?.Trim() ?? string.Empty;

        if (IsComposePlaceholderOnly(detected, uia, ocr))
            return true;

        if (string.IsNullOrWhiteSpace(detected) && string.IsNullOrWhiteSpace(uia))
            return true;

        return !StillContainsSentDraft(sentText, composeAfter);
    }

    private static string PickAppearanceProbeText(string text)
    {
        var trimmed = text.Trim();
        if (trimmed.Length <= 120)
            return trimmed;

        var tail = trimmed.Length > 100 ? trimmed[^100..] : trimmed;
        var lastLine = trimmed.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .LastOrDefault();
        if (!string.IsNullOrWhiteSpace(lastLine) && lastLine.Length >= 12)
            return lastLine;

        return tail;
    }

    private static bool IsComposePlaceholderOnly(string detected, string uia, string ocr)
    {
        static bool IsPlaceholderOrEmpty(string value) =>
            string.IsNullOrWhiteSpace(value) || WhatsAppOcrQualityHelper.HasComposePlaceholder(value);

        return IsPlaceholderOrEmpty(detected) &&
               IsPlaceholderOrEmpty(uia) &&
               (string.IsNullOrWhiteSpace(ocr) ||
                WhatsAppOcrQualityHelper.HasComposePlaceholder(ocr) ||
                IsPlaceholderOrEmpty(ocr));
    }

    private async Task<WhatsAppComposeProbe.ComposeProbeSnapshot> ProbeComposeAfterInsertAsync(
        long windowHandle,
        string expectedText,
        CancellationToken cancellationToken)
    {
        WhatsAppComposeProbe.ComposeProbeSnapshot? best = null;
        int[] delaysMs = [0, 300, 500];

        foreach (var delay in delaysMs)
        {
            if (delay > 0)
                await Task.Delay(delay, cancellationToken).ConfigureAwait(false);

            var snap = await _composeProbe.ProbeAsync(windowHandle, "after-insert", cancellationToken)
                .ConfigureAwait(false);
            best = snap;

            if (WhatsAppSendTextMatcher.DraftMatches(expectedText, snap.DetectedText) ||
                WhatsAppSendTextMatcher.DraftMatches(expectedText, snap.OcrText) ||
                WhatsAppSendTextMatcher.DraftMatches(expectedText, snap.UiaText) ||
                WhatsAppSendTextMatcher.DraftMatchesRelaxed(expectedText, snap))
            {
                return snap;
            }
        }

        return best ?? new WhatsAppComposeProbe.ComposeProbeSnapshot();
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

    private static (bool Success, bool ClipboardVerified, string? ClipboardReadBack, string Strategy) InjectViaClipboard(
        long windowHandle,
        string text)
    {
        var active = WhatsAppConversationStateHelper.GetActiveConversationTitle(windowHandle);
        if (active is not null && WhatsAppChatNameRules.IsSystemOrListViewTitle(active))
            return (false, false, null, "ClipboardKeyboard");

        string? originalClipboard = null;
        try
        {
            if (Clipboard.ContainsText())
                originalClipboard = Clipboard.GetText();
        }
        catch { /* ignore */ }

        try
        {
            if (!WhatsAppKeyboardAutomation.FocusComposeArea(windowHandle))
                return (false, false, null, "ClipboardKeyboard");

            Clipboard.SetText(text);
            Thread.Sleep(80);
            SendChord(VkControl, VkV);
            Thread.Sleep(120);

            WhatsAppOperationTrace.Instance.KeyboardInsertConfirmed = true;
            WhatsAppOperationTrace.Instance.LastInputStrategy = "ClipboardKeyboard";
            WhatsAppOperationTrace.Instance.LastInsertedText = text;

            return (true, false, null, WhatsAppOperationTrace.Instance.LastInputStrategy);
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

    private static string? ReadClipboardComposeText()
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

    private async Task<(
        bool Delivered,
        string Strategy,
        DateTime? SentAt,
        WhatsAppComposeProbe.ComposeProbeSnapshot ComposeAfter,
        bool ComposeEmpty)> TryDeliverSendAsync(
        long windowHandle,
        string draftText,
        SendTraceBuilder traceBuilder,
        CancellationToken cancellationToken,
        bool strictMessageEvidence)
    {
        (string Name, Func<long, (bool Ok, bool KeyDown, bool KeyUp, long Focused, string Class, DateTime SentAt)> Action)[] strategies =
            strictMessageEvidence
                // Fetch relay safety mode: avoid UI traversal strategies that can open menus.
                ? [("Enter", TryEnterKey), ("SendInput-Enter", TrySendInputEnter), ("Ctrl+Enter", TryCtrlEnter), ("UIA-SendButton", TryUiaSendButton)]
                : [("Enter", TryEnterKey), ("SendInput-Enter", TrySendInputEnter), ("Ctrl+Enter", TryCtrlEnter), ("UIA-SendButton", TryUiaSendButton), ("Tab-Send-Space", TryTabSendSpace), ("OCR-SendButtonClick", TryOcrSendButtonClick)];

        WhatsAppComposeProbe.ComposeProbeSnapshot? lastCompose = null;
        foreach (var (name, action) in strategies)
        {
            await Task.Delay(120, cancellationToken).ConfigureAwait(false);
            var result = await _staManager.InvokeAsync(() =>
            {
                if (!WhatsAppConversationStateHelper.IsConversationOpen(windowHandle))
                    return (false, false, false, 0L, string.Empty, default);

                WhatsAppKeyboardAutomation.FocusComposeArea(windowHandle);
                return action(windowHandle);
            }, cancellationToken).ConfigureAwait(false);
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
        Thread.Sleep(150);
        var (focusedHandle, focusedClass) = WhatsAppSendFocusHelper.GetFocusedControlInfo();
        var down = SendVirtualKey(WindowActionNativeMethods.VK_RETURN, keyUp: false);
        var up = SendVirtualKey(WindowActionNativeMethods.VK_RETURN, keyUp: true);
        var sentAt = DateTime.UtcNow;
        return (down && up, down, up, focusedHandle, focusedClass, sentAt);
    }

    private static (bool Ok, bool KeyDown, bool KeyUp, long Focused, string Class, DateTime SentAt) TryCtrlEnter(long windowHandle)
    {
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
        if (!WhatsAppLayoutClickHelper.TryGetRegionCenter(windowHandle, "ComposeArea", out var composeX, out var composeY))
            return (false, false, false, 0, string.Empty, default);

        if (!WhatsAppCaptureHandleResolver.TryGetScreenBounds(
                WhatsAppCaptureHandleResolver.ResolveCaptureBoundsHandle(windowHandle),
                out var rect,
                out var width,
                out _))
        {
            return (false, false, false, 0, string.Empty, default);
        }

        var x = rect.Left + (int)(width * 0.97);
        var y = composeY;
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
        Thread.Sleep(200);

        var (focusedHandle, focusedClass) = WhatsAppSendFocusHelper.GetFocusedControlInfo();
        var keyDown = SendVirtualKey(WindowActionNativeMethods.VK_RETURN, keyUp: false);
        var keyUp = SendVirtualKey(WindowActionNativeMethods.VK_RETURN, keyUp: true);
        var sentAt = DateTime.UtcNow;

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

        public void SetInjection(bool success, string strategy, bool clipboardVerified = false, string? clipboardReadBack = null)
        {
            _injectionSuccess = success;
            _injectionStrategy = clipboardVerified ? $"{strategy}+verified" : strategy;
            if (!string.IsNullOrWhiteSpace(clipboardReadBack))
                _detectedAfterInsert = clipboardReadBack;
        }

        public void SetInsertionProof(
            string expected,
            WhatsAppComposeProbe.ComposeProbeSnapshot snap,
            bool match,
            string? clipboardReadBack = null)
        {
            _detectedAfterInsert = !string.IsNullOrWhiteSpace(snap.DetectedText)
                ? snap.DetectedText
                : clipboardReadBack ?? snap.DetectedText;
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
