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
    /// Send guard: right-pane active header only — never treat sidebar/search list names as target open.
    /// </summary>
    public static bool ConfirmsActiveConversationHeader(Snapshot snap, string chatName, bool? composeReady = null)
    {
        if (string.IsNullOrWhiteSpace(chatName))
            return false;

        if (RightPaneHeaderMatches(snap, chatName))
            return true;

        var headerLine = ReadRightPaneHeaderLine(snap);
        if (string.IsNullOrWhiteSpace(headerLine))
            return false;

        return NamesFuzzyMatch(chatName, headerLine);
    }

    /// <summary>
    /// True when the right-pane header shows a clearly different chat (ignores sidebar/search names).
    /// </summary>
    public static bool ShowsActiveDifferentChat(Snapshot snap, string expectedChatName)
    {
        var headerLine = ReadRightPaneHeaderLine(snap);
        if (string.IsNullOrWhiteSpace(headerLine))
            return false;
        if (!WhatsAppChatNameRules.IsLikelyChatName(headerLine))
            return false;
        if (NamesFuzzyMatch(expectedChatName, headerLine))
            return false;

        return !WhatsAppChatNameRules.OcrLikelyMatches(expectedChatName, headerLine) &&
               VisualChatDetector.ChatNameMatchConfidence(headerLine, expectedChatName)
               < WhatsAppConversationGate.DifferentChatMaxConfidence;
    }

    /// <summary>
    /// OCR-only send guard using active header only (no sidebar name bleed).
    /// </summary>
    public static bool LiveConversationReadyForStrictHeaderPaste(Snapshot snap, string chatName, bool composeReady)
    {
        if (ShowsActiveDifferentChat(snap, chatName))
            return false;

        if (LooksLikeChatListWithoutConversation(snap))
            return false;

        if (ConfirmsActiveConversationHeader(snap, chatName, composeReady))
            return true;

        return composeReady && ConfirmsActiveConversationHeader(snap, chatName, composeReady);
    }

    /// <summary>
    /// OCR-only send guard: paste only when the target conversation is visibly open right now.
    /// Session flags from verify are intentionally ignored — user may have closed the chat.
    /// </summary>
    public static bool LiveConversationReadyForPaste(Snapshot snap, string chatName, bool composeReady)
    {
        if (ShowsClearlyDifferentChat(snap, chatName))
            return false;

        if (ConfirmsTargetConversation(snap, chatName))
            return true;

        if (LooksLikeChatListWithoutConversation(snap))
            return false;

        return composeReady && ConfirmsTargetConversation(snap, chatName, composeReady);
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
    /// True when header OCR shows a clearly different chat name (never paste into this conversation).
    /// </summary>
    public static bool ShowsClearlyDifferentChat(Snapshot snap, string expectedChatName)
    {
        var text = snap.Ocr.Text ?? string.Empty;
        if (SearchTypedNameVisible(snap, expectedChatName) &&
            (WhatsAppOcrQualityHelper.HasComposePlaceholder(text) || ConfirmsConversationReady(snap)))
        {
            return false;
        }

        if (NameAppearsInSnapshot(snap, expectedChatName) ||
            RightPaneHeaderMatches(snap, expectedChatName) ||
            ActiveSearchResultMatches(snap, expectedChatName))
        {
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
