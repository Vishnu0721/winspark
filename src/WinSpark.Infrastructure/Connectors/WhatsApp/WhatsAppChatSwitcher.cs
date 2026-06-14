using Microsoft.Extensions.Logging;
using WinSpark.AI.Agents.Communication;
using WinSpark.Domain.Interfaces.Connectors;
using WinSpark.Domain.Interfaces.Vision;
using WinSpark.Domain.Models.Connectors;
using WinSpark.Domain.Models.Vision;
using WinSpark.Infrastructure.Native;
using WinSpark.Infrastructure.Services.WhatsApp;

namespace WinSpark.Infrastructure.Connectors.WhatsApp;

public sealed class WhatsAppChatSwitcher : IWhatsAppChatSwitcher
{
    private static readonly TimeSpan AfterClickDelay = TimeSpan.FromMilliseconds(750);
    private static readonly TimeSpan AfterSearchDelay = TimeSpan.FromMilliseconds(800);
    private static readonly TimeSpan AfterActionVerifyDelay = TimeSpan.FromMilliseconds(550);

    private readonly IWhatsAppSidebarScanner _sidebarScanner;
    private readonly IWhatsAppVisualLayoutService _layout;
    private readonly IWindowVisualCaptureService _capture;
    private readonly IOcrService _ocr;
    private readonly ILogger<WhatsAppChatSwitcher> _logger;

    public WhatsAppChatSwitcher(
        IWhatsAppSidebarScanner sidebarScanner,
        IWhatsAppVisualLayoutService layout,
        IWindowVisualCaptureService capture,
        IOcrService ocr,
        ILogger<WhatsAppChatSwitcher> logger)
    {
        _sidebarScanner = sidebarScanner;
        _layout = layout;
        _capture = capture;
        _ocr = ocr;
        _logger = logger;
    }

    public async Task<WhatsAppChatSwitchResult> SwitchToChatAsync(
        string chatName,
        long? windowHandle = null,
        WhatsAppChatSwitchOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        options ??= new WhatsAppChatSwitchOptions();
        var strictUnreadOnly = options.StrictUnreadOnly;

        if (string.IsNullOrWhiteSpace(chatName))
        {
            return new WhatsAppChatSwitchResult
            {
                Success = false,
                ChatName = chatName,
                FailureReason = "Chat name is empty."
            };
        }

        var handle = _sidebarScanner.ResolveWhatsAppHandle(windowHandle);
        if (handle <= 0)
        {
            return new WhatsAppChatSwitchResult
            {
                Success = false,
                ChatName = chatName,
                FailureReason = "WhatsApp window not found."
            };
        }

        var previousForeground = WhatsAppForegroundHelper.CaptureForegroundHandle();
        try
        {
            if (await IsChatOpenAsync(handle, chatName, cancellationToken).ConfigureAwait(false))
            {
                _logger.LogInformation("[ChatSwitch] {Chat} already open", chatName);
                return BuildSuccess(chatName, "AlreadyOpen", chatName);
            }

            if (options.HasTrustedClickCoords)
            {
                var trusted = new WhatsAppSidebarChatInfo
                {
                    ChatName = chatName,
                    UnreadCount = 1,
                    ClickScreenX = options.TrustedClickScreenX,
                    ClickScreenY = options.TrustedClickScreenY
                };
                var trustedClick = await TryClickChatRowAsync(handle, trusted, cancellationToken).ConfigureAwait(false);
                if (trustedClick.Success)
                    return trustedClick;
            }

            var scan = await _sidebarScanner.ScanAsync(handle, requireForegroundCapture: false, cancellationToken)
                .ConfigureAwait(false);
            var match = FindUnreadMatch(chatName, scan.Chats);
            if (match is not null && HasValidClickCoords(match))
            {
                var clicked = await TryClickChatRowAsync(handle, match, cancellationToken).ConfigureAwait(false);
                if (clicked.Success)
                    return clicked;
            }

            scan = await _sidebarScanner.ScanAsync(handle, requireForegroundCapture: true, cancellationToken)
                .ConfigureAwait(false);
            match = FindUnreadMatch(chatName, scan.Chats);
            if (match is not null && HasValidClickCoords(match))
            {
                var clicked = await TryClickChatRowAsync(handle, match, cancellationToken).ConfigureAwait(false);
                if (clicked.Success)
                    return clicked;
            }

            if (strictUnreadOnly)
            {
                return new WhatsAppChatSwitchResult
                {
                    Success = false,
                    ChatName = chatName,
                    Strategy = "StrictUnread",
                    FailureReason = "Unread chat not found in verified sidebar scan — click Refresh incoming list.",
                    ActiveConversationTitle = chatName
                };
            }

            var visible = await TryFindVisibleRowAsync(handle, chatName, cancellationToken).ConfigureAwait(false);
            if (visible is not null)
            {
                var clicked = await TryClickChatRowAsync(handle, visible, cancellationToken).ConfigureAwait(false);
                if (clicked.Success)
                    return clicked;
            }

            var searched = await TrySearchFallbackAsync(handle, chatName, cancellationToken).ConfigureAwait(false);
            if (searched.Success)
                return searched;

            return new WhatsAppChatSwitchResult
            {
                Success = false,
                ChatName = chatName,
                Strategy = searched.Strategy,
                FailureReason = searched.FailureReason ?? "Chat not found in sidebar or search.",
                ActiveConversationTitle = chatName
            };
        }
        finally
        {
            WhatsAppForegroundHelper.TryRestoreForeground(previousForeground);
        }
    }

    private async Task<WhatsAppChatSwitchResult> TryClickChatRowAsync(
        long handle,
        WhatsAppSidebarChatInfo chat,
        CancellationToken cancellationToken)
    {
        if (!WhatsAppKeyboardAutomation.FocusWindow(handle))
        {
            return new WhatsAppChatSwitchResult
            {
                Success = false,
                ChatName = chat.ChatName,
                Strategy = "ClickRow",
                FailureReason = "Could not focus WhatsApp."
            };
        }

        WhatsAppMouseHelper.ClickScreen(chat.ClickScreenX, chat.ClickScreenY);
        await Task.Delay(AfterClickDelay, cancellationToken).ConfigureAwait(false);

        return await BuildResultAfterActionAsync(handle, chat.ChatName, "ClickRow", cancellationToken)
            .ConfigureAwait(false);
    }

    private async Task<WhatsAppSidebarChatInfo?> TryFindVisibleRowAsync(
        long handle,
        string chatName,
        CancellationToken cancellationToken)
    {
        if (_sidebarScanner is not WhatsAppSidebarScanner scanner)
            return null;

        var (ocr, region, screenRect) = await scanner.CaptureVisibleChatListAsync(handle, cancellationToken).ConfigureAwait(false);
        if (!ocr.Success)
            return null;

        var rows = WhatsAppUnreadChatListParser.ParseVisibleChatRows(ocr, region.Width, region.Height);
        foreach (var row in rows)
        {
            if (!WhatsAppUnreadChatListParser.NamesMatch(chatName, row.ChatName))
                continue;

            return new WhatsAppSidebarChatInfo
            {
                ChatName = row.ChatName,
                UnreadCount = row.UnreadCount,
                ClickScreenX = screenRect.Left + region.X + row.ClickRegionX,
                ClickScreenY = screenRect.Top + region.Y + row.ClickRegionY
            };
        }

        return null;
    }

    private async Task<WhatsAppChatSwitchResult> TrySearchFallbackAsync(
        long handle,
        string chatName,
        CancellationToken cancellationToken)
    {
        if (!WhatsAppCaptureHandleResolver.TryGetScreenBounds(handle, out var screenRect, out var windowWidth, out var windowHeight))
        {
            return new WhatsAppChatSwitchResult
            {
                Success = false,
                ChatName = chatName,
                Strategy = "Search",
                FailureReason = "Could not read window bounds for search."
            };
        }

        if (!WhatsAppKeyboardAutomation.FocusWindow(handle))
        {
            return new WhatsAppChatSwitchResult
            {
                Success = false,
                ChatName = chatName,
                Strategy = "Search",
                FailureReason = "Could not focus WhatsApp for search."
            };
        }

        var searchRegion = _layout.GetRegion(windowWidth, windowHeight, "SearchBox");
        var clickX = screenRect.Left + searchRegion.X + searchRegion.Width / 2;
        var clickY = screenRect.Top + searchRegion.Y + searchRegion.Height / 2;
        WhatsAppMouseHelper.ClickScreen(clickX, clickY);
        await Task.Delay(200, cancellationToken).ConfigureAwait(false);

        WhatsAppKeyboardAutomation.SendSelectAll(handle);
        await Task.Delay(80, cancellationToken).ConfigureAwait(false);
        WhatsAppKeyboardAutomation.SendUnicodeTextPublic(chatName);
        await Task.Delay(AfterSearchDelay, cancellationToken).ConfigureAwait(false);

        var firstResultY = screenRect.Top + searchRegion.Y + searchRegion.Height + Math.Max(24, searchRegion.Height);
        var firstResultX = screenRect.Left + searchRegion.X + searchRegion.Width / 2;
        WhatsAppMouseHelper.ClickScreen(firstResultX, firstResultY);
        await Task.Delay(AfterClickDelay, cancellationToken).ConfigureAwait(false);

        var result = await BuildResultAfterActionAsync(handle, chatName, "Search", cancellationToken)
            .ConfigureAwait(false);
        if (!result.Success)
            WhatsAppKeyboardAutomation.SendVirtualKeyPublic(0x1B);

        return result;
    }

    private async Task<WhatsAppChatSwitchResult> BuildResultAfterActionAsync(
        long handle,
        string chatName,
        string strategy,
        CancellationToken cancellationToken)
    {
        var title = GetActiveTitle(handle);
        if (TitleMatches(chatName, title))
        {
            _logger.LogInformation("[ChatSwitch] Opened {Chat} via {Strategy} (title)", chatName, strategy);
            return BuildSuccess(chatName, strategy, CommunicationWindowParser.ExtractConversationTitle(title, "- WhatsApp"));
        }

        if (await VerifyChatOpenedAsync(handle, chatName, cancellationToken).ConfigureAwait(false))
        {
            _logger.LogInformation("[ChatSwitch] Opened {Chat} via {Strategy} (header OCR)", chatName, strategy);
            return BuildSuccess(chatName, $"{strategy}+HeaderOcr", chatName);
        }

        WhatsAppKeyboardAutomation.ScrollChatToBottom(handle);
        await Task.Delay(500, cancellationToken).ConfigureAwait(false);
        if (await VerifyChatOpenedAsync(handle, chatName, cancellationToken).ConfigureAwait(false))
        {
            _logger.LogInformation("[ChatSwitch] Opened {Chat} via {Strategy} (header OCR retry)", chatName, strategy);
            return BuildSuccess(chatName, $"{strategy}+HeaderOcr+Retry", chatName);
        }

        _logger.LogWarning(
            "[ChatSwitch] {Chat} via {Strategy} — action completed but header OCR inconclusive (title='{Title}')",
            chatName,
            strategy,
            title);

        return BuildSuccess(chatName, $"{strategy}+Unverified", chatName);
    }

    private async Task<bool> IsChatOpenAsync(long handle, string chatName, CancellationToken cancellationToken)
    {
        var title = GetActiveTitle(handle);
        if (TitleMatches(chatName, title))
            return true;

        return await VerifyChatOpenedAsync(handle, chatName, cancellationToken).ConfigureAwait(false);
    }

    private async Task<bool> VerifyChatOpenedAsync(long handle, string chatName, CancellationToken cancellationToken)
    {
        if (!WhatsAppCaptureHandleResolver.TryGetScreenBounds(handle, out _, out var windowWidth, out var windowHeight))
            return false;

        if (!WhatsAppKeyboardAutomation.FocusWindow(handle))
            return false;

        WhatsAppKeyboardAutomation.ScrollChatToBottom(handle);
        await Task.Delay(AfterActionVerifyDelay, cancellationToken).ConfigureAwait(false);

        var (fullBytes, _) = await WhatsAppSidebarCaptureHelper
            .CaptureFullWindowScreenAsync(_capture, handle, cancellationToken)
            .ConfigureAwait(false);

        if (fullBytes.Length > 0 && SidebarCaptureQuality.HasUsableCapture(fullBytes))
        {
            var fullOcr = WhatsAppUnreadChatListParser.NormalizeOcrResult(
                await _ocr.ExtractTextAsync(fullBytes, cancellationToken).ConfigureAwait(false));

            if (WhatsAppUnreadChatListParser.ConversationHeaderMatches(fullOcr, windowWidth, windowHeight, chatName))
                return true;
        }

        var headerRegion = _layout.GetRegion(windowWidth, windowHeight, "ChatHeader");
        var headerBytes = await WhatsAppSidebarCaptureHelper
            .CaptureRegionBestEffortAsync(_capture, handle, headerRegion, cancellationToken)
            .ConfigureAwait(false);

        if (headerBytes.Length == 0)
            return false;

        var headerOcr = await _ocr.ExtractTextAsync(headerBytes, cancellationToken).ConfigureAwait(false);
        var headerLine = headerOcr.Text?
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .FirstOrDefault(line =>
                !string.IsNullOrWhiteSpace(line) &&
                !line.Contains("WhatsApp", StringComparison.OrdinalIgnoreCase)) ?? string.Empty;

        return VisualChatDetector.ChatNameMatchConfidence(headerLine, chatName) >= 0.7;
    }

    private static WhatsAppChatSwitchResult BuildSuccess(string chatName, string strategy, string activeTitle) =>
        new()
        {
            Success = true,
            ChatName = chatName,
            Strategy = strategy,
            ActiveConversationTitle = string.IsNullOrWhiteSpace(activeTitle) ? chatName : activeTitle
        };

    private static WhatsAppSidebarChatInfo? FindUnreadMatch(string requested, IReadOnlyList<WhatsAppSidebarChatInfo> chats)
    {
        foreach (var chat in chats)
        {
            if (chat.UnreadCount <= 0)
                continue;

            if (WhatsAppUnreadChatListParser.NamesMatch(requested, chat.ChatName))
                return chat;
        }

        return null;
    }

    private static WhatsAppSidebarChatInfo? FindMatch(string requested, IReadOnlyList<WhatsAppSidebarChatInfo> chats)
    {
        foreach (var chat in chats)
        {
            if (WhatsAppUnreadChatListParser.NamesMatch(requested, chat.ChatName))
                return chat;
        }

        return null;
    }

    private static bool HasValidClickCoords(WhatsAppSidebarChatInfo chat) =>
        chat.ClickScreenX > 0 && chat.ClickScreenY > 0;

    private static bool TitleMatches(string chatName, string windowTitle)
    {
        var active = CommunicationWindowParser.ExtractConversationTitle(windowTitle, "- WhatsApp");
        if (string.IsNullOrWhiteSpace(active))
            active = windowTitle.Trim();

        return WhatsAppUnreadChatListParser.NamesMatch(chatName, active);
    }

    private static string GetActiveTitle(long handle)
    {
        var hwnd = new IntPtr(handle);
        if (!WindowActionNativeMethods.IsWindow(hwnd))
            return string.Empty;

        var length = NativeMethods.GetWindowTextLength(hwnd);
        if (length <= 0)
            return string.Empty;

        var builder = new System.Text.StringBuilder(length + 1);
        _ = NativeMethods.GetWindowText(hwnd, builder, builder.Capacity);
        return builder.ToString();
    }
}
