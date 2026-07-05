using WinSpark.Domain.Interfaces.Connectors;
using WinSpark.Domain.Interfaces.Vision;
using WinSpark.Domain.Utilities;
using WinSpark.Infrastructure.Services.WhatsApp;

namespace WinSpark.Infrastructure.Connectors.WhatsApp;

public enum WhatsAppConversationState
{
    /// <summary>Nothing conclusive on screen (empty welcome panel, transitional, or unreadable).</summary>
    NoChatOpen,

    /// <summary>The requested chat is confirmed open and typable.</summary>
    TargetOpen,

    /// <summary>A different, real chat is open (never paste here).</summary>
    WrongChatOpen
}

public readonly record struct WhatsAppConversationGateResult(
    WhatsAppConversationState State,
    string? ActiveChatName,
    bool ComposeVisible)
{
    public bool IsTargetOpen => State == WhatsAppConversationState.TargetOpen;
    public bool IsWrongChat => State == WhatsAppConversationState.WrongChatOpen;
}

/// <summary>
/// SINGLE source of truth for "is the target chat open?" — used by verify, send, the
/// session fast-path, and the switcher accept step so every layer agrees.
///
/// One rule (matches the proven working spec):
///   * <see cref="WhatsAppConversationState.WrongChatOpen"/> — a DIFFERENT likely chat name
///     is shown (UIA window title or chat-header OCR). Highest priority; never paste here.
///   * <see cref="WhatsAppConversationState.TargetOpen"/> — header (UIA title or header-crop
///     OCR) matches the target, OR compose is visible AND a header-band OCR match for the
///     target is present.
///   * <see cref="WhatsAppConversationState.NoChatOpen"/> — empty welcome panel or nothing
///     conclusive.
///
/// Compose alone is NEVER "open". A header-band match WITHOUT visible compose is NEVER
/// "open" (that guards against matching the name still sitting in the search box).
/// At most three OCR captures per evaluation (header crop, compose region, full window).
/// </summary>
public static class WhatsAppConversationGate
{
    // Internal (not private) so other WhatsApp-automation decision points in this assembly
    // — e.g. WhatsAppChatSwitcher's own wrong-chat check — use the exact same cutoff as this
    // gate instead of an independently hardcoded copy that can silently drift out of sync.
    internal const double DifferentChatMaxConfidence = 0.55;

    public static async Task<WhatsAppConversationGateResult> EvaluateAsync(
        long handle,
        string chatName,
        IWindowVisualCaptureService capture,
        IOcrService ocr,
        IWhatsAppVisualLayoutService layout,
        CancellationToken cancellationToken)
    {
        if (handle <= 0 || string.IsNullOrWhiteSpace(chatName))
            return new WhatsAppConversationGateResult(WhatsAppConversationState.NoChatOpen, null, false);

        // Screen capture only works when WhatsApp is the true foreground window.
        await WhatsAppSidebarCaptureHelper.EnsureWhatsAppForegroundAsync(handle, cancellationToken).ConfigureAwait(false);
        await Task.Delay(200, cancellationToken).ConfigureAwait(false);

        var composeVisible = WhatsAppConversationStateHelper.HasVisibleComposeInput(handle);

        // 1) UIA window/conversation title — cheapest, strongest signal.
        var uiaTitle = WhatsAppConversationStateHelper.GetActiveConversationTitle(handle);
        if (!string.IsNullOrWhiteSpace(uiaTitle) &&
            !WhatsAppChatNameRules.IsSystemOrListViewTitle(uiaTitle) &&
            WhatsAppChatNameRules.IsLikelyChatName(uiaTitle))
        {
            if (NamesMatch(chatName, uiaTitle) ||
                WhatsAppChatNameRules.OcrLikelyMatches(chatName, uiaTitle))
                return new WhatsAppConversationGateResult(WhatsAppConversationState.TargetOpen, uiaTitle, composeVisible);

            if (IsClearlyDifferentChat(chatName, uiaTitle) &&
                !WhatsAppFullWindowScreenOcr.NamesFuzzyMatch(chatName, uiaTitle))
                return new WhatsAppConversationGateResult(WhatsAppConversationState.WrongChatOpen, uiaTitle, composeVisible);
        }

        if (!WhatsAppCaptureHandleResolver.TryGetScreenBounds(handle, out _, out var width, out var height))
            return new WhatsAppConversationGateResult(WhatsAppConversationState.NoChatOpen, uiaTitle, composeVisible);

        // 2) Chat-header crop OCR — match target or detect a different chat.
        var headerLine = await ReadHeaderLineAsync(handle, width, height, capture, ocr, layout, cancellationToken)
            .ConfigureAwait(false);
        if (!string.IsNullOrWhiteSpace(headerLine))
        {
            if (NamesMatch(chatName, headerLine) ||
                WhatsAppChatNameRules.OcrLikelyMatches(chatName, headerLine) ||
                VisualChatDetector.ChatNameMatchConfidence(headerLine, chatName) >= 0.7)
            {
                return new WhatsAppConversationGateResult(WhatsAppConversationState.TargetOpen, headerLine, composeVisible);
            }

            // Header crop OCR often truncates contact names — defer wrong-chat to full-window step 3.
        }

        // 3) Compose + header-band. Compose must be present for a band match to count.
        if (!composeVisible)
        {
            composeVisible = await WhatsAppComposeDetector
                .HasComposeReadyFastAsync(handle, capture, ocr, layout, cancellationToken)
                .ConfigureAwait(false);
        }

        var (fullBytes, _) = await WhatsAppSidebarCaptureHelper
            .CaptureFullWindowScreenAsync(capture, handle, cancellationToken)
            .ConfigureAwait(false);
        if (fullBytes.Length == 0)
        {
            return new WhatsAppConversationGateResult(WhatsAppConversationState.NoChatOpen, uiaTitle, composeVisible);
        }

        var fullOcr = WhatsAppUnreadChatListParser.NormalizeOcrResult(
            await ocr.ExtractTextAsync(fullBytes, cancellationToken).ConfigureAwait(false));

        var fullText = fullOcr.Text ?? string.Empty;

        var fullSnap = new WhatsAppFullWindowScreenOcr.Snapshot(fullOcr, width, height);

        // Full-window path (primary for WebView2): compose ready + name match.
        if ((WhatsAppOcrQualityHelper.HasComposePlaceholder(fullText) || composeVisible) &&
            !WhatsAppOcrQualityHelper.LooksLikeEmptyConversationPanel(fullText))
        {
            if (WhatsAppUnreadChatListParser.ConversationHeaderMatches(fullOcr, width, height, chatName) ||
                WhatsAppUnreadChatListParser.HeaderBandContainsChatName(fullOcr, width, height, chatName) ||
                WhatsAppFullWindowScreenOcr.ActiveSearchResultMatches(fullSnap, chatName) ||
                WhatsAppFullWindowScreenOcr.NameAppearsInSnapshot(fullSnap, chatName) ||
                WhatsAppFullWindowScreenOcr.SearchTypedNameVisible(fullSnap, chatName))
            {
                return new WhatsAppConversationGateResult(WhatsAppConversationState.TargetOpen, chatName, true);
            }
        }

        if (composeVisible &&
            (WhatsAppUnreadChatListParser.ConversationHeaderMatches(fullOcr, width, height, chatName) ||
             WhatsAppUnreadChatListParser.HeaderBandContainsChatName(fullOcr, width, height, chatName)))
        {
            return new WhatsAppConversationGateResult(WhatsAppConversationState.TargetOpen, chatName, true);
        }

        if (!WhatsAppOcrQualityHelper.LooksLikeEmptyConversationPanel(fullText) &&
            WhatsAppFullWindowScreenOcr.ConfirmsTargetConversation(fullSnap, chatName))
        {
            return new WhatsAppConversationGateResult(WhatsAppConversationState.TargetOpen, chatName, composeVisible);
        }

        if (WhatsAppOcrQualityHelper.LooksLikeEmptyConversationPanel(fullOcr.Text))
            return new WhatsAppConversationGateResult(WhatsAppConversationState.NoChatOpen, uiaTitle, composeVisible);

        var activeName = !string.IsNullOrWhiteSpace(headerLine) ? headerLine : uiaTitle;
        if (!string.IsNullOrWhiteSpace(activeName) &&
            WhatsAppChatNameRules.IsLikelyChatName(activeName) &&
            IsClearlyDifferentChat(chatName, activeName) &&
            !WhatsAppFullWindowScreenOcr.NamesFuzzyMatch(chatName, activeName) &&
            !WhatsAppFullWindowScreenOcr.NameAppearsInSnapshot(fullSnap, chatName) &&
            !WhatsAppFullWindowScreenOcr.ActiveSearchResultMatches(fullSnap, chatName) &&
            !WhatsAppFullWindowScreenOcr.SearchTypedNameVisible(fullSnap, chatName))
        {
            return new WhatsAppConversationGateResult(WhatsAppConversationState.WrongChatOpen, activeName, composeVisible);
        }

        return new WhatsAppConversationGateResult(WhatsAppConversationState.NoChatOpen, uiaTitle, composeVisible);
    }

    /// <summary>Convenience: true only when the requested chat is confirmed open.</summary>
    public static async Task<bool> IsTargetOpenAsync(
        long handle,
        string chatName,
        IWindowVisualCaptureService capture,
        IOcrService ocr,
        IWhatsAppVisualLayoutService layout,
        CancellationToken cancellationToken) =>
        (await EvaluateAsync(handle, chatName, capture, ocr, layout, cancellationToken).ConfigureAwait(false))
        .IsTargetOpen;

    /// <summary>Convenience: true only when a DIFFERENT real chat is open.</summary>
    public static async Task<bool> IsWrongChatOpenAsync(
        long handle,
        string chatName,
        IWindowVisualCaptureService capture,
        IOcrService ocr,
        IWhatsAppVisualLayoutService layout,
        CancellationToken cancellationToken) =>
        (await EvaluateAsync(handle, chatName, capture, ocr, layout, cancellationToken).ConfigureAwait(false))
        .IsWrongChat;

    private static async Task<string> ReadHeaderLineAsync(
        long handle,
        int width,
        int height,
        IWindowVisualCaptureService capture,
        IOcrService ocr,
        IWhatsAppVisualLayoutService layout,
        CancellationToken cancellationToken)
    {
        var headerRegion = layout.GetRegion(width, height, "ChatHeader");
        var headerBytes = await WhatsAppSidebarCaptureHelper
            .CaptureRegionBestEffortAsync(capture, handle, headerRegion, cancellationToken)
            .ConfigureAwait(false);
        if (headerBytes.Length == 0)
            return string.Empty;

        var headerOcr = await ocr.ExtractTextAsync(headerBytes, cancellationToken).ConfigureAwait(false);
        var line = headerOcr.Text?
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .FirstOrDefault(l =>
                !string.IsNullOrWhiteSpace(l) &&
                !l.Contains("WhatsApp", StringComparison.OrdinalIgnoreCase) &&
                !l.Equals("Chats", StringComparison.OrdinalIgnoreCase) &&
                !l.Equals("All", StringComparison.OrdinalIgnoreCase) &&
                !l.Equals("Search", StringComparison.OrdinalIgnoreCase)) ?? string.Empty;

        return WhatsAppChatNameRules.IsLikelyChatName(line) ? line.Trim() : string.Empty;
    }

    private static bool NamesMatch(string expected, string candidate)
    {
        if (string.IsNullOrWhiteSpace(expected) || string.IsNullOrWhiteSpace(candidate))
            return false;

        if (string.Equals(expected.Trim(), candidate.Trim(), StringComparison.OrdinalIgnoreCase))
            return true;

        return WhatsAppChatNameRules.ChatNamesMatch(expected, candidate);
    }

    /// <summary>A visible chat name is "different" only when it neither matches nor OCR-resembles the target.</summary>
    private static bool IsClearlyDifferentChat(string expected, string candidate) =>
        !NamesMatch(expected, candidate) &&
        !WhatsAppChatNameRules.OcrLikelyMatches(expected, candidate) &&
        VisualChatDetector.ChatNameMatchConfidence(candidate, expected) < DifferentChatMaxConfidence;
}
