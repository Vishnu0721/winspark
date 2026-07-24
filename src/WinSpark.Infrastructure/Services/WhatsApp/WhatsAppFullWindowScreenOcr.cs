using WinSpark.Domain.Interfaces.Connectors;
using WinSpark.Domain.Interfaces.Vision;
using WinSpark.Domain.Models.Vision;
using WinSpark.Domain.Utilities;
using WinSpark.Infrastructure.Connectors.WhatsApp;

namespace WinSpark.Infrastructure.Services.WhatsApp;

/// <summary>
/// Full-window screen capture + OCR for WhatsApp WebView2.
/// Regional crops (8% header, 20% compose) miss text that is clearly visible in full screenshots.
/// </summary>
internal static class WhatsAppFullWindowScreenOcr
{
    internal sealed record Snapshot(OcrExtractionResult Ocr, int Width, int Height);

    /// <summary>Read-only breakdown of paste-readiness matchers — diagnostics only, no send side effects.</summary>
    internal sealed record PasteReadinessDiagnostic(
        bool ReadyForPaste,
        bool ClearlyDifferent,
        bool ConfirmsTarget,
        bool LooksLikeChatListOnly,
        bool ComposeReady,
        string RightPaneHeaderLine,
        bool NameAnywhereInSnapshot,
        bool RightPaneHeaderMatches,
        bool ActiveSearchResultMatches,
        bool SearchTypedNameVisible,
        IReadOnlyList<string> ConfirmReasons,
        IReadOnlyList<string> BlockReasons)
    {
        public string Summary =>
            $"ready={ReadyForPaste}, header='{RightPaneHeaderLine}', confirms=[{string.Join(',', ConfirmReasons)}], " +
            $"blocks=[{string.Join(',', BlockReasons)}], clearlyDifferent={ClearlyDifferent}, " +
            $"nameAnywhere={NameAnywhereInSnapshot}, rightHeader={RightPaneHeaderMatches}";
    }

    /// <summary>
    /// ConfirmOpen fail-fast: consecutive compose-ready attempts with empty right-pane header.
    /// Does not authorize paste and does not change match thresholds.
    /// </summary>
    public const int ConfirmOpenHeaderBlindFailFastAttempts = 3;

    /// <summary>
    /// True when compose looks ready but right-pane header OCR is empty — typical Dark-theme blind spot.
    /// Not used for paste authorization.
    /// </summary>
    public static bool IsHeaderOcrBlindForConfirm(PasteReadinessDiagnostic d) =>
        d.ComposeReady &&
        !d.ReadyForPaste &&
        !d.ConfirmsTarget &&
        !d.ClearlyDifferent &&
        !d.LooksLikeChatListOnly &&
        string.IsNullOrWhiteSpace(d.RightPaneHeaderLine);

    public static bool ShouldFailFastOnHeaderOcrBlind(int consecutiveBlindAttempts) =>
        consecutiveBlindAttempts >= ConfirmOpenHeaderBlindFailFastAttempts;

    public static async Task<Snapshot?> CaptureAsync(
        IWindowVisualCaptureService capture,
        IOcrService ocr,
        long handle,
        CancellationToken cancellationToken)
    {
        if (handle <= 0)
            return null;

        await WhatsAppSidebarCaptureHelper.EnsureWhatsAppForegroundAsync(handle, cancellationToken)
            .ConfigureAwait(false);
        await Task.Delay(200, cancellationToken).ConfigureAwait(false);

        var boundsHandle = WhatsAppCaptureHandleResolver.ResolveCaptureBoundsHandle(handle);
        if (boundsHandle <= 0)
            boundsHandle = handle;

        if (!WhatsAppCaptureHandleResolver.TryGetScreenBounds(boundsHandle, out _, out var width, out var height))
            return null;

        var (bytes, _) = await WhatsAppSidebarCaptureHelper
            .CaptureFullWindowScreenAsync(capture, boundsHandle, cancellationToken)
            .ConfigureAwait(false);

        if (bytes.Length == 0)
            return null;

        var ocrResult = WhatsAppUnreadChatListParser.NormalizeOcrResult(
            await ocr.ExtractTextAsync(bytes, cancellationToken).ConfigureAwait(false));

        return new Snapshot(ocrResult, width, height);
    }

    /// <summary>
    /// True when the right pane shows a typable conversation (compose placeholder visible, welcome panel gone)
    /// and the requested chat name appears somewhere in the full-window OCR (header, search results, etc.).
    /// </summary>
    public static bool ConfirmsTargetConversation(Snapshot snap, string chatName)
    {
        return ConfirmsTargetConversation(snap, chatName, composeReady: null);
    }

    /// <param name="composeReady">When true, accept name match even if OCR missed the compose placeholder.</param>
    public static bool ConfirmsTargetConversation(Snapshot snap, string chatName, bool? composeReady)
    {
        var text = snap.Ocr.Text ?? string.Empty;
        if (string.IsNullOrWhiteSpace(text))
            return false;

        var ocrCompose = WhatsAppOcrQualityHelper.HasComposePlaceholder(text);
        var ready = composeReady ?? ocrCompose;

        if (!ready)
        {
            // Send path: garbled header on an open conversation panel (compose OCR often missed on contacts).
            if (!WhatsAppOcrQualityHelper.LooksLikeEmptyConversationPanel(text))
            {
                var headerLine = ReadRightPaneHeaderLine(snap);
                if (NamesFuzzyMatch(chatName, headerLine))
                    return true;
            }

            return false;
        }

        if (WhatsAppOcrQualityHelper.LooksLikeEmptyConversationPanel(text) && !ocrCompose)
            return false;

        if (RightPaneHeaderMatches(snap, chatName) ||
            ActiveSearchResultMatches(snap, chatName) ||
            NameAppearsInSnapshot(snap, chatName) ||
            SearchTypedNameVisible(snap, chatName))
        {
            return true;
        }

        if (!WhatsAppOcrQualityHelper.LooksLikeEmptyConversationPanel(text))
        {
            var headerLine = ReadRightPaneHeaderLine(snap);
            if (NamesFuzzyMatch(chatName, headerLine))
                return true;
        }

        return false;
    }

    /// <summary>
    /// Send-only confirmation: right-pane header evidence required — never sidebar-only
    /// <see cref="NameAppearsInSnapshot"/> or left search row alone.
    /// Verify/search paths continue to use <see cref="ConfirmsTargetConversation"/>.
    /// </summary>
    public static bool ConfirmsTargetForPaste(Snapshot snap, string chatName) =>
        ConfirmsTargetForPaste(snap, chatName, composeReady: null);

    /// <param name="composeReady">When true, accept search-typed name during search→open transition.</param>
    public static bool ConfirmsTargetForPaste(Snapshot snap, string chatName, bool? composeReady)
    {
        var text = snap.Ocr.Text ?? string.Empty;
        if (string.IsNullOrWhiteSpace(text))
            return false;

        var ocrCompose = WhatsAppOcrQualityHelper.HasComposePlaceholder(text);
        var ready = composeReady ?? ocrCompose;

        if (!ready)
        {
            if (!WhatsAppOcrQualityHelper.LooksLikeEmptyConversationPanel(text))
            {
                var headerLine = ReadRightPaneHeaderLine(snap);
                if (NamesFuzzyMatch(chatName, headerLine))
                    return true;
            }

            return false;
        }

        if (WhatsAppOcrQualityHelper.LooksLikeEmptyConversationPanel(text) && !ocrCompose)
            return false;

        if (RightPaneHeaderMatches(snap, chatName))
            return true;

        if (SearchTypedNameVisible(snap, chatName))
        {
            var headerLine = ReadRightPaneHeaderLine(snap);
            if (string.IsNullOrWhiteSpace(headerLine) || NamesFuzzyMatch(chatName, headerLine))
                return true;
        }

        if (!WhatsAppOcrQualityHelper.LooksLikeEmptyConversationPanel(text))
        {
            var headerLine = ReadRightPaneHeaderLine(snap);
            if (NamesFuzzyMatch(chatName, headerLine))
                return true;
        }

        return false;
    }

    /// <summary>
    /// After keyboard search, the typed query stays in the search bar — strongest contact verify signal.
    /// </summary>
    public static bool SearchTypedNameVisible(Snapshot snap, string chatName)
    {
        if (string.IsNullOrWhiteSpace(chatName))
            return false;

        var text = snap.Ocr.Text ?? string.Empty;
        if (!text.Contains("Chats", StringComparison.OrdinalIgnoreCase))
            return false;

        var stripped = WhatsAppChatNameRules.StripDecorations(chatName);
        if (stripped.Length < 3)
            return false;

        return text.Contains(stripped, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>True when the right-pane header OCR likely shows the requested chat.</summary>
    public static bool RightPaneHeaderMatches(Snapshot snap, string chatName)
    {
        if (string.IsNullOrWhiteSpace(chatName))
            return false;

        var headerLine = ReadRightPaneHeaderLine(snap);
        if (!string.IsNullOrWhiteSpace(headerLine) && NamesFuzzyMatch(chatName, headerLine))
            return true;

        return WhatsAppUnreadChatListParser.ConversationHeaderMatches(snap.Ocr, snap.Width, snap.Height, chatName);
    }

    /// <summary>
    /// Fuzzy match used for wrong-chat guards — tolerates OCR header typos on contact names.
    /// </summary>
    public static bool NamesFuzzyMatch(string expected, string? candidate)
    {
        if (string.IsNullOrWhiteSpace(expected) || string.IsNullOrWhiteSpace(candidate))
            return false;

        if (WhatsAppChatNameRules.OcrLikelyMatches(expected, candidate))
            return true;

        return VisualChatDetector.ChatNameMatchConfidence(candidate, expected) >= 0.55;
    }

    /// <summary>
    /// Search panel still open (groups or contacts). Accept a matching row on the left when compose is ready.
    /// </summary>
    public static bool ActiveSearchResultMatches(Snapshot snap, string chatName)
    {
        if (string.IsNullOrWhiteSpace(chatName) || snap.Width <= 0 || snap.Height <= 0)
            return false;

        var text = snap.Ocr.Text ?? string.Empty;
        if (!text.Contains("Chats", StringComparison.OrdinalIgnoreCase) &&
            !text.Contains("Messages", StringComparison.OrdinalIgnoreCase) &&
            !text.Contains("Groups in common", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var left = snap.Width * 0.28;
        var top = snap.Height * 0.06;
        var bottom = snap.Height * 0.35;

        foreach (var line in snap.Ocr.Lines)
        {
            if (string.IsNullOrWhiteSpace(line.Text))
                continue;

            var centerX = line.BoundingBox.X + line.BoundingBox.Width / 2.0;
            var centerY = line.BoundingBox.Y + line.BoundingBox.Height / 2.0;
            if (centerX >= left || centerY < top || centerY > bottom)
                continue;

            if (!WhatsAppChatNameRules.IsLikelyChatName(line.Text))
                continue;

            if (WhatsAppChatNameRules.OcrLikelyMatches(chatName, line.Text))
                return true;
        }

        return false;
    }

    /// <inheritdoc cref="ActiveSearchResultMatches"/>
    public static bool ContactSearchResultMatches(Snapshot snap, string chatName) =>
        ActiveSearchResultMatches(snap, chatName);

    /// <summary>True when only the chat list is visible — no target conversation panel open.</summary>
    public static bool LooksLikeChatListWithoutConversation(Snapshot snap)
    {
        var text = snap.Ocr.Text ?? string.Empty;
        if (string.IsNullOrWhiteSpace(text))
            return false;

        if (WhatsAppOcrQualityHelper.LooksLikeEmptyConversationPanel(text))
            return true;

        if (!text.Contains("Chats", StringComparison.OrdinalIgnoreCase))
            return false;

        if (WhatsAppOcrQualityHelper.HasComposePlaceholder(text))
            return false;

        return string.IsNullOrWhiteSpace(ReadRightPaneHeaderLine(snap));
    }

    /// <summary>
    /// OCR-only send guard: paste only when the target conversation is visibly open right now.
    /// Session flags from verify are intentionally ignored — user may have closed the chat.
    /// </summary>
    public static bool LiveConversationReadyForPaste(Snapshot snap, string chatName, bool composeReady)
    {
        if (ShowsClearlyDifferentChat(snap, chatName))
            return false;

        if (ConfirmsTargetForPaste(snap, chatName))
            return true;

        if (LooksLikeChatListWithoutConversation(snap))
            return false;

        return composeReady && ConfirmsTargetForPaste(snap, chatName, composeReady);
    }

    /// <summary>
    /// Explains which OCR matchers fired for paste readiness — mirrors <see cref="LiveConversationReadyForPaste"/>
    /// without changing send behavior.
    /// </summary>
    public static PasteReadinessDiagnostic DiagnoseLiveConversationReadyForPaste(
        Snapshot snap,
        string chatName,
        bool composeReady)
    {
        var confirmReasons = CollectPasteConfirmReasons(snap, chatName, composeReady);
        var clearlyDifferent = ShowsClearlyDifferentChat(snap, chatName);
        var confirmsTarget = ConfirmsTargetForPaste(snap, chatName, composeReady);
        var chatListOnly = LooksLikeChatListWithoutConversation(snap);
        var ready = LiveConversationReadyForPaste(snap, chatName, composeReady);

        var blockReasons = new List<string>();
        if (clearlyDifferent)
            blockReasons.Add("ShowsClearlyDifferentChat");
        if (chatListOnly)
            blockReasons.Add("LooksLikeChatListWithoutConversation");
        if (!confirmsTarget && !composeReady)
            blockReasons.Add("NoTargetConfirmationAndComposeNotReady");
        if (NameAppearsInSnapshot(snap, chatName) && !confirmsTarget)
            blockReasons.Add("SidebarOnlyNameMatch");

        return new PasteReadinessDiagnostic(
            ready,
            clearlyDifferent,
            confirmsTarget,
            chatListOnly,
            composeReady,
            ReadRightPaneHeaderLine(snap),
            NameAppearsInSnapshot(snap, chatName),
            RightPaneHeaderMatches(snap, chatName),
            ActiveSearchResultMatches(snap, chatName),
            SearchTypedNameVisible(snap, chatName),
            confirmReasons,
            blockReasons);
    }

    private static List<string> CollectPasteConfirmReasons(Snapshot snap, string chatName, bool composeReady)
    {
        var reasons = new List<string>();
        var text = snap.Ocr.Text ?? string.Empty;
        var ocrCompose = WhatsAppOcrQualityHelper.HasComposePlaceholder(text);
        var ready = composeReady || ocrCompose;

        if (RightPaneHeaderMatches(snap, chatName))
            reasons.Add("RightPaneHeaderMatches");

        if (SearchTypedNameVisible(snap, chatName))
        {
            var headerLine = ReadRightPaneHeaderLine(snap);
            if (string.IsNullOrWhiteSpace(headerLine) || NamesFuzzyMatch(chatName, headerLine))
                reasons.Add("SearchTypedNameVisible");
        }

        if (!ready &&
            !WhatsAppOcrQualityHelper.LooksLikeEmptyConversationPanel(text))
        {
            var headerLine = ReadRightPaneHeaderLine(snap);
            if (NamesFuzzyMatch(chatName, headerLine))
                reasons.Add("GarbledHeaderFuzzyMatch");
        }

        if (ready &&
            !WhatsAppOcrQualityHelper.LooksLikeEmptyConversationPanel(text))
        {
            var headerLine = ReadRightPaneHeaderLine(snap);
            if (!reasons.Contains("RightPaneHeaderMatches") && NamesFuzzyMatch(chatName, headerLine))
                reasons.Add("HeaderLineFuzzyMatch");
        }

        // Informational only — these do not authorize paste under ConfirmsTargetForPaste.
        if (NameAppearsInSnapshot(snap, chatName) &&
            !reasons.Contains("RightPaneHeaderMatches") &&
            !reasons.Contains("HeaderLineFuzzyMatch") &&
            !reasons.Contains("GarbledHeaderFuzzyMatch"))
        {
            reasons.Add("NameAppearsInSnapshot(sidebarOnly)");
        }

        if (ActiveSearchResultMatches(snap, chatName) &&
            !reasons.Contains("RightPaneHeaderMatches") &&
            !reasons.Contains("SearchTypedNameVisible"))
        {
            reasons.Add("ActiveSearchResultMatches(searchOnly)");
        }

        return reasons;
    }

    /// <summary>True when any conversation is open (compose ready, not the empty welcome panel).</summary>
    public static bool ConfirmsConversationReady(Snapshot snap)
    {
        var text = snap.Ocr.Text ?? string.Empty;
        if (string.IsNullOrWhiteSpace(text))
            return false;

        if (WhatsAppOcrQualityHelper.LooksLikeEmptyConversationPanel(text))
            return false;

        return WhatsAppOcrQualityHelper.HasComposePlaceholder(text);
    }

    public static bool NameAppearsInSnapshot(Snapshot snap, string chatName)
    {
        if (string.IsNullOrWhiteSpace(chatName))
            return false;

        if (WhatsAppUnreadChatListParser.ConversationHeaderMatches(snap.Ocr, snap.Width, snap.Height, chatName) ||
            WhatsAppUnreadChatListParser.HeaderBandContainsChatName(snap.Ocr, snap.Width, snap.Height, chatName))
        {
            return true;
        }

        foreach (var line in snap.Ocr.Lines)
        {
            if (string.IsNullOrWhiteSpace(line.Text))
                continue;

            if (WhatsAppChatNameRules.OcrLikelyMatches(chatName, line.Text))
                return true;
        }

        var stripped = WhatsAppChatNameRules.StripDecorations(chatName);
        if (stripped.Length >= 3 &&
            (snap.Ocr.Text?.Contains(stripped, StringComparison.OrdinalIgnoreCase) ?? false))
        {
            return true;
        }

        return false;
    }

    /// <summary>
    /// True when right-pane header OCR shows a clearly different chat name (never paste here).
    /// Sidebar-only name visibility does not suppress this — Phase 2 / dark-theme safety.
    /// </summary>
    public static bool ShowsClearlyDifferentChat(Snapshot snap, string expectedChatName)
    {
        var text = snap.Ocr.Text ?? string.Empty;
        if (SearchTypedNameVisible(snap, expectedChatName) &&
            (WhatsAppOcrQualityHelper.HasComposePlaceholder(text) || ConfirmsConversationReady(snap)))
        {
            var typedHeader = ReadRightPaneHeaderLine(snap);
            if (string.IsNullOrWhiteSpace(typedHeader) || NamesFuzzyMatch(expectedChatName, typedHeader))
                return false;
        }

        // Right-pane evidence that the target is open — not sidebar-only.
        if (RightPaneHeaderMatches(snap, expectedChatName))
            return false;

        // Search transition: typed/query row may match while header is empty or matching.
        // A clearly different right-pane header still means wrong chat.
        if (ActiveSearchResultMatches(snap, expectedChatName))
        {
            var searchHeader = ReadRightPaneHeaderLine(snap);
            if (string.IsNullOrWhiteSpace(searchHeader) || NamesFuzzyMatch(expectedChatName, searchHeader))
                return false;
        }

        var headerLine = ReadRightPaneHeaderLine(snap);
        if (string.IsNullOrWhiteSpace(headerLine))
            return false;

        if (NamesFuzzyMatch(expectedChatName, headerLine))
            return false;

        return !WhatsAppChatNameRules.OcrLikelyMatches(expectedChatName, headerLine) &&
               VisualChatDetector.ChatNameMatchConfidence(headerLine, expectedChatName)
               < WhatsAppConversationGate.DifferentChatMaxConfidence;
    }

    private static string ReadRightPaneHeaderLine(Snapshot snap)
    {
        if (snap.Width <= 0)
            return string.Empty;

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

            if (line.Text.Contains("WhatsApp", StringComparison.OrdinalIgnoreCase))
                continue;

            if (WhatsAppChatNameRules.IsLikelyChatName(line.Text))
                return line.Text.Trim();
        }

        return string.Empty;
    }
}
