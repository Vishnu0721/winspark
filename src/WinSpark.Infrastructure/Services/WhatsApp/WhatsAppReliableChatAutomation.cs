using Microsoft.Extensions.Logging;
using WinSpark.Domain.Interfaces.Automation;
using WinSpark.Domain.Interfaces.Connectors;
using WinSpark.Domain.Interfaces.Vision;
using WinSpark.Domain.Utilities;
using WinSpark.Infrastructure.Connectors.WhatsApp;

namespace WinSpark.Infrastructure.Services.WhatsApp;

public readonly record struct ReliableChatResult(bool Success, bool WrongChat, string MatchedName, string Detail);

/// <summary>
/// Reliable WhatsApp Desktop automation: full-window screen OCR + keyboard search/open.
/// No clipboard probe strings, no regional-only OCR that misses visible UI.
/// </summary>
public sealed class WhatsAppReliableChatAutomation
{
    private const ushort VkDelete = 0x2E;
    private const ushort VkDown = 0x28;
    private const ushort VkEnter = 0x0D;

    private readonly IAutomationThreadManager _sta;
    private readonly IWindowVisualCaptureService _capture;
    private readonly IOcrService _ocr;
    private readonly IWhatsAppVisualLayoutService _layout;
    private readonly ILogger<WhatsAppReliableChatAutomation> _logger;

    public WhatsAppReliableChatAutomation(
        IAutomationThreadManager sta,
        IWindowVisualCaptureService capture,
        IOcrService ocr,
        IWhatsAppVisualLayoutService layout,
        ILogger<WhatsAppReliableChatAutomation> logger)
    {
        _sta = sta;
        _capture = capture;
        _ocr = ocr;
        _layout = layout;
        _logger = logger;
    }

    public async Task<ReliableChatResult> OpenAndVerifyAsync(long handle, string chatName, CancellationToken cancellationToken)
    {
        chatName = chatName?.Trim() ?? string.Empty;
        if (handle <= 0)
            return new ReliableChatResult(false, false, chatName, "WhatsApp window not found.");
        if (chatName.Length == 0)
            return new ReliableChatResult(false, false, chatName, "Chat name is empty.");

        var pre = await CaptureAndEvaluateAsync(handle, chatName, cancellationToken).ConfigureAwait(false);
        if (pre.IsTargetOpen)
        {
            _logger.LogInformation("[Reliable] '{Chat}' already open", chatName);
            return new ReliableChatResult(true, false, pre.MatchedName ?? chatName, "Already open");
        }

        // Wrong chat or stale search — always run keyboard search to open the requested chat.
        var navigated = await _sta.InvokeAsync(() => SearchOpenAndFocusCompose(handle, chatName), cancellationToken)
            .ConfigureAwait(false);
        if (!navigated)
            return new ReliableChatResult(false, false, chatName, "Could not bring WhatsApp to the foreground.");

        return await ConfirmOpenAsync(handle, chatName, cancellationToken).ConfigureAwait(false);
    }

    public async Task<ReliableChatResult> SendAsync(long handle, string chatName, string message, CancellationToken cancellationToken)
    {
        chatName = chatName?.Trim() ?? string.Empty;
        if (handle <= 0)
            return new ReliableChatResult(false, false, chatName, "WhatsApp window not found.");
        if (string.IsNullOrWhiteSpace(message))
            return new ReliableChatResult(false, false, chatName, "Message text is empty.");

        var pre = await CaptureAndEvaluateAsync(handle, chatName, cancellationToken).ConfigureAwait(false);
        if (!pre.IsTargetOpen)
        {
            if (!await CanPasteWithoutReopenAsync(handle, chatName, cancellationToken).ConfigureAwait(false))
            {
                var navigated = await _sta.InvokeAsync(() => SearchOpenAndFocusCompose(handle, chatName), cancellationToken)
                    .ConfigureAwait(false);
                if (!navigated)
                    return new ReliableChatResult(false, false, chatName, "Could not bring WhatsApp to the foreground.");

                var confirmed = await ConfirmOpenAsync(handle, chatName, cancellationToken).ConfigureAwait(false);
                if (!confirmed.Success)
                    return confirmed;
            }
        }

        // Paste the real message only — no probe typing, no Ctrl+A/C readback.
        var sent = await _sta.InvokeAsync(
                () => WhatsAppKeyboardAutomation.TrySendFetchRelayMessage(handle, message),
                cancellationToken)
            .ConfigureAwait(false);

        if (!sent)
        {
            return new ReliableChatResult(false, false, chatName,
                "Could not paste and send — keep the chat open with compose visible and try again.");
        }

        _logger.LogInformation("[Reliable] Sent to '{Chat}' via paste+Enter", chatName);
        return new ReliableChatResult(true, false, chatName, "Sent via paste+Enter");
    }

    private async Task<bool> CanPasteWithoutReopenAsync(long handle, string chatName, CancellationToken cancellationToken)
    {
        var snap = await WhatsAppFullWindowScreenOcr.CaptureAsync(_capture, _ocr, handle, cancellationToken)
            .ConfigureAwait(false);
        if (snap is null)
            return false;

        var composeReady = await _sta.InvokeAsync(
                () => WhatsAppConversationStateHelper.HasVisibleComposeInput(handle) ||
                      WhatsAppConversationStateHelper.WaitForVisibleComposeInput(handle, 1500),
                cancellationToken)
            .ConfigureAwait(false);

        return WhatsAppFullWindowScreenOcr.LiveConversationReadyForPaste(snap, chatName, composeReady);
    }

    private async Task<ReliableChatResult> ConfirmOpenAsync(long handle, string chatName, CancellationToken cancellationToken)
    {
        var headerBlindStreak = 0;

        foreach (var delayMs in new[] { 500, 1000, 1500, 2000, 3000, 4000 })
        {
            await Task.Delay(delayMs, cancellationToken).ConfigureAwait(false);

            var eval = await CaptureAndEvaluateAsync(handle, chatName, cancellationToken).ConfigureAwait(false);
            if (eval.IsTargetOpen)
            {
                _logger.LogInformation("[Reliable] Verified '{Chat}' via full-window OCR", chatName);
                return new ReliableChatResult(true, false, eval.MatchedName ?? chatName,
                    $"Opened '{chatName}' and verified on screen");
            }

            if (eval.IsWrongChat)
            {
                // OCR often reads the correct contact name but still flags wrong-chat when the
                // search panel is open — keep polling instead of failing on a false mismatch.
                if (WhatsAppFullWindowScreenOcr.NamesFuzzyMatch(chatName, eval.MatchedName))
                    continue;

                return new ReliableChatResult(false, true, eval.MatchedName ?? string.Empty,
                    $"A different chat ('{eval.MatchedName}') opened — check the exact name of '{chatName}'.");
            }

            // Diagnostics + fail-fast only. Success / wrong-chat / paste rules unchanged.
            if (eval.Diagnostic is { } diagnostic)
            {
                _logger.LogInformation(
                    "[Reliable] ConfirmOpen '{Chat}': {Summary}",
                    chatName,
                    diagnostic.Summary);

                if (WhatsAppFullWindowScreenOcr.IsHeaderOcrBlindForConfirm(diagnostic))
                {
                    headerBlindStreak++;
                    if (WhatsAppFullWindowScreenOcr.ShouldFailFastOnHeaderOcrBlind(headerBlindStreak))
                    {
                        _logger.LogWarning(
                            "[Reliable] Fail-fast '{Chat}': header OCR empty for {Count} compose-ready attempts (Dark theme likely)",
                            chatName,
                            headerBlindStreak);
                        return new ReliableChatResult(false, false, chatName,
                            WhatsAppChatOpenFailureMessages.HeaderOcrUnreadable(chatName));
                    }
                }
                else
                {
                    headerBlindStreak = 0;
                }
            }
        }

        _logger.LogWarning("[Reliable] Full-window OCR could not confirm '{Chat}'", chatName);
        return new ReliableChatResult(false, false, chatName,
            $"Could not open '{chatName}' — use the exact name shown in WhatsApp search.");
    }

    private async Task<FullWindowEval> CaptureAndEvaluateAsync(long handle, string chatName, CancellationToken cancellationToken)
    {
        await _sta.InvokeAsync(() => WhatsAppForegroundHelper.TryEnsureWhatsAppForegroundSync(handle, 5, 200), cancellationToken)
            .ConfigureAwait(false);
        await Task.Delay(250, cancellationToken).ConfigureAwait(false);

        var snap = await WhatsAppFullWindowScreenOcr.CaptureAsync(_capture, _ocr, handle, cancellationToken)
            .ConfigureAwait(false);

        if (snap is null)
            return new FullWindowEval(false, false, null, null);

        var composeReady = await _sta.InvokeAsync(
                () => WhatsAppConversationStateHelper.HasVisibleComposeInput(handle),
                cancellationToken)
            .ConfigureAwait(false);

        var diagnostic = WhatsAppFullWindowScreenOcr.DiagnoseLiveConversationReadyForPaste(
            snap, chatName, composeReady);

        if (diagnostic.ConfirmsTarget)
            return new FullWindowEval(true, false, chatName, diagnostic);

        if (WhatsAppFullWindowScreenOcr.ShowsClearlyDifferentChat(snap, chatName))
        {
            var headerName = ReadHeaderName(snap);
            if (!WhatsAppFullWindowScreenOcr.NamesFuzzyMatch(chatName, headerName))
                return new FullWindowEval(false, true, headerName, diagnostic);
        }

        // Gate fallback (uses same Phase 2-aligned TargetOpen rules).
        var gate = await GateAsync(handle, chatName, cancellationToken).ConfigureAwait(false);
        if (gate.IsTargetOpen)
            return new FullWindowEval(true, false, gate.ActiveChatName ?? chatName, diagnostic);

        if (gate.IsWrongChat)
        {
            if (!WhatsAppFullWindowScreenOcr.NamesFuzzyMatch(chatName, gate.ActiveChatName))
                return new FullWindowEval(false, true, gate.ActiveChatName, diagnostic);
        }

        return new FullWindowEval(false, false, null, diagnostic);
    }

    private static string? ReadHeaderName(WhatsAppFullWindowScreenOcr.Snapshot snap)
    {
        var rightPane = ReadRightPaneHeaderName(snap);
        if (!string.IsNullOrWhiteSpace(rightPane))
            return rightPane;

        var bottom = snap.Height * 0.16;
        foreach (var line in snap.Ocr.Lines.OrderBy(l => l.BoundingBox.Y))
        {
            if (string.IsNullOrWhiteSpace(line.Text))
                continue;
            var centerY = line.BoundingBox.Y + line.BoundingBox.Height / 2.0;
            if (centerY > bottom)
                continue;
            if (WhatsAppChatNameRules.IsLikelyChatName(line.Text))
                return line.Text.Trim();
        }

        return null;
    }

    private static string? ReadRightPaneHeaderName(WhatsAppFullWindowScreenOcr.Snapshot snap)
    {
        if (snap.Width <= 0)
            return null;

        var left = snap.Width * 0.20;
        var bottom = snap.Height * 0.16;
        foreach (var line in snap.Ocr.Lines.OrderBy(l => l.BoundingBox.Y))
        {
            if (string.IsNullOrWhiteSpace(line.Text))
                continue;

            var centerX = line.BoundingBox.X + line.BoundingBox.Width / 2.0;
            var centerY = line.BoundingBox.Y + line.BoundingBox.Height / 2.0;
            if (centerX < left || centerY > bottom)
                continue;

            if (WhatsAppChatNameRules.IsLikelyChatName(line.Text))
                return line.Text.Trim();
        }

        return null;
    }

    private Task<WhatsAppConversationGateResult> GateAsync(long handle, string chatName, CancellationToken cancellationToken) =>
        WhatsAppConversationGate.EvaluateAsync(handle, chatName, _capture, _ocr, _layout, cancellationToken);

    private readonly record struct FullWindowEval(
        bool IsTargetOpen,
        bool IsWrongChat,
        string? MatchedName,
        WhatsAppFullWindowScreenOcr.PasteReadinessDiagnostic? Diagnostic);

    private static bool SearchOpenAndFocusCompose(long handle, string chatName)
    {
        if (!EnsureWhatsAppForeground(handle))
            return false;

        return PrepareSearchField(handle, chatName);
    }

    /// <summary>Focus search, clear any previous query, type the new chat name, and open it.</summary>
    private static bool PrepareSearchField(long handle, string chatName)
    {
        WhatsAppLayoutClickHelper.TryClickSearchBoxSafe(handle);
        Thread.Sleep(300);
        WhatsAppKeyboardAutomation.FocusWindow(handle);
        WhatsAppKeyboardAutomation.SendFindShortcut(handle);
        Thread.Sleep(400);

        WhatsAppKeyboardAutomation.SendSelectAll(handle);
        Thread.Sleep(120);
        WhatsAppKeyboardAutomation.SendVirtualKeyPublic(VkDelete);
        Thread.Sleep(200);

        if (!WhatsAppKeyboardAutomation.SendUnicodeTextPublic(chatName))
            return false;

        Thread.Sleep(1400);

        WhatsAppKeyboardAutomation.SendVirtualKeyPublic(VkDown);
        Thread.Sleep(300);
        WhatsAppKeyboardAutomation.SendVirtualKeyPublic(VkEnter);
        Thread.Sleep(1200);

        // Focus the open conversation header — never click the message thread (URLs / "Read more").
        WhatsAppLayoutClickHelper.TryClickRightPaneHeaderSafe(handle);
        Thread.Sleep(300);

        return true;
    }

    private static bool EnsureWhatsAppForeground(long handle)
    {
        if (!WhatsAppForegroundHelper.TryEnsureWhatsAppForegroundSync(handle, 8, 250))
            return false;

        WhatsAppKeyboardAutomation.FocusWindow(handle);
        Thread.Sleep(300);
        return true;
    }
}
