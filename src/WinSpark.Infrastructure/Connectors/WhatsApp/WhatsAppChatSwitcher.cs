using Microsoft.Extensions.Logging;
using WinSpark.AI.Agents.Communication;
using WinSpark.Domain.Interfaces.Connectors;
using WinSpark.Domain.Interfaces.Vision;
using WinSpark.Domain.Models.Connectors;
using WinSpark.Domain.Models.Vision;
using WinSpark.Domain.Utilities;
using WinSpark.Infrastructure.Native;
using WinSpark.Infrastructure.Services.WhatsApp;

namespace WinSpark.Infrastructure.Connectors.WhatsApp;

public sealed class WhatsAppChatSwitcher : IWhatsAppChatSwitcher
{
    private static readonly TimeSpan AfterClickDelay = TimeSpan.FromMilliseconds(450);
    private static readonly TimeSpan AfterSearchDelay = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan AfterActionVerifyDelay = TimeSpan.FromMilliseconds(350);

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
            if (await IsChatOpenAsync(handle, chatName, options, cancellationToken).ConfigureAwait(false))
            {
                _logger.LogInformation("[ChatSwitch] {Chat} already open", chatName);
                return BuildSuccess(chatName, "AlreadyOpen", chatName);
            }

            if (options.SearchFallbackOnly)
                return await TrySearchFallbackAsync(handle, chatName, options.RequireVerifiedChatOpen, options, cancellationToken)
                    .ConfigureAwait(false);

            var sidebarOcrContainsChat = false;

            if (options.HasTrustedClickCoords &&
                WhatsAppConversationStateHelper.IsClickInChatListRegion(handle, options.TrustedClickScreenX, options.TrustedClickScreenY))
            {
                sidebarOcrContainsChat = true;
                var trusted = new WhatsAppSidebarChatInfo
                {
                    ChatName = chatName,
                    UnreadCount = 1,
                    ClickScreenX = options.TrustedClickScreenX,
                    ClickScreenY = options.TrustedClickScreenY
                };
                var trustedClick = await TryClickChatRowAsync(handle, trusted, options.RequireVerifiedChatOpen, options, cancellationToken).ConfigureAwait(false);
                if (trustedClick.Success)
                    return trustedClick;

                if (await IsChatOpenAfterSettleAsync(handle, chatName, options, cancellationToken).ConfigureAwait(false) &&
                    await VerifyChatOpenedAsync(handle, chatName, options, cancellationToken).ConfigureAwait(false))
                {
                    return BuildSuccess(chatName, "TrustedClick+SettledOpen", chatName);
                }

                if (options.SkipSidebarScanFallback)
                {
                    return new WhatsAppChatSwitchResult
                    {
                        Success = false,
                        ChatName = chatName,
                        Strategy = "TrustedClickOnly",
                        FailureReason = trustedClick.FailureReason ?? $"Trusted sidebar click did not open '{chatName}'.",
                        ActiveConversationTitle = chatName
                    };
                }
            }

            if (options.SkipSidebarScanFallback)
            {
                return new WhatsAppChatSwitchResult
                {
                    Success = false,
                    ChatName = chatName,
                    Strategy = "SidebarOnly",
                    FailureReason = $"Group '{chatName}' needs a bound sidebar click — scroll until visible, then save the binding again.",
                    ActiveConversationTitle = chatName
                };
            }

            var scan = await _sidebarScanner.ScanAsync(handle, requireForegroundCapture: false, cancellationToken)
                .ConfigureAwait(false);
            sidebarOcrContainsChat |= SidebarContainsChat(chatName, scan.Chats);
            var match = FindUnreadMatch(chatName, scan.Chats);
            if (match is not null && HasValidClickCoords(handle, match))
            {
                var clicked = await TryClickChatRowAsync(handle, match, options.RequireVerifiedChatOpen, options, cancellationToken).ConfigureAwait(false);
                if (clicked.Success)
                    return clicked;
            }

            match = FindMatch(chatName, scan.Chats);
            if (match is not null && HasValidClickCoords(handle, match))
            {
                var clicked = await TryClickChatRowAsync(handle, match, options.RequireVerifiedChatOpen, options, cancellationToken).ConfigureAwait(false);
                if (clicked.Success)
                    return clicked;
            }

            scan = await _sidebarScanner.ScanAsync(handle, requireForegroundCapture: true, cancellationToken)
                .ConfigureAwait(false);
            sidebarOcrContainsChat |= SidebarContainsChat(chatName, scan.Chats);
            match = FindUnreadMatch(chatName, scan.Chats);
            if (match is not null && HasValidClickCoords(handle, match))
            {
                var clicked = await TryClickChatRowAsync(handle, match, options.RequireVerifiedChatOpen, options, cancellationToken).ConfigureAwait(false);
                if (clicked.Success)
                    return clicked;
            }

            match = FindMatch(chatName, scan.Chats);
            if (match is not null && HasValidClickCoords(handle, match))
            {
                var clicked = await TryClickChatRowAsync(handle, match, options.RequireVerifiedChatOpen, options, cancellationToken).ConfigureAwait(false);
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
                sidebarOcrContainsChat = true;
                var clicked = await TryClickChatRowAsync(handle, visible, options.RequireVerifiedChatOpen, options, cancellationToken).ConfigureAwait(false);
                if (clicked.Success)
                    return clicked;
            }

            if (options.RequireSidebarOcrMatch && !sidebarOcrContainsChat)
            {
                return new WhatsAppChatSwitchResult
                {
                    Success = false,
                    ChatName = chatName,
                    Strategy = "OcrSidebar",
                    FailureReason = $"Group '{chatName}' not found in WhatsApp sidebar (OCR). Open Chats and scroll until '{chatName}' is visible.",
                    ActiveConversationTitle = chatName
                };
            }

            if (options.SkipSearchFallback)
            {
                if (await IsChatOpenAfterSettleAsync(handle, chatName, options, cancellationToken).ConfigureAwait(false) &&
                    await VerifyChatOpenedAsync(handle, chatName, options, cancellationToken).ConfigureAwait(false))
                {
                    return BuildSuccess(chatName, "TargetOpenAfterScan", chatName);
                }

                return new WhatsAppChatSwitchResult
                {
                    Success = false,
                    ChatName = chatName,
                    Strategy = "SidebarOnly",
                    FailureReason = $"Group '{chatName}' not found in visible sidebar — scroll until it appears, then retry.",
                    ActiveConversationTitle = chatName
                };
            }

            var searched = await TrySearchFallbackAsync(handle, chatName, options.RequireVerifiedChatOpen, options, cancellationToken).ConfigureAwait(false);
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
            if (!options.SuppressForegroundRestore)
                WhatsAppForegroundHelper.TryRestoreForeground(previousForeground);
        }
    }

    private async Task<WhatsAppChatSwitchResult> TryClickChatRowAsync(
        long handle,
        WhatsAppSidebarChatInfo chat,
        bool requireVerified,
        WhatsAppChatSwitchOptions options,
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

        if (!WhatsAppMouseHelper.TryClickWhatsAppWindow(handle, chat.ClickScreenX, chat.ClickScreenY))
        {
            return new WhatsAppChatSwitchResult
            {
                Success = false,
                ChatName = chat.ChatName,
                Strategy = "ClickRow",
                FailureReason = "Could not click chat row — WhatsApp is not focused."
            };
        }
        await Task.Delay(AfterClickDelay, cancellationToken).ConfigureAwait(false);

        return await BuildResultAfterActionAsync(handle, chat.ChatName, "ClickRow", requireVerified, options, cancellationToken)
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
        bool requireVerified,
        WhatsAppChatSwitchOptions options,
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
        if (!WhatsAppMouseHelper.TryClickWhatsAppWindow(handle, clickX, clickY))
        {
            return new WhatsAppChatSwitchResult
            {
                Success = false,
                ChatName = chatName,
                Strategy = "Search",
                FailureReason = "Could not focus WhatsApp search box."
            };
        }

        await Task.Delay(200, cancellationToken).ConfigureAwait(false);
        _ = WhatsAppMouseHelper.TryClickWhatsAppWindow(handle, clickX, clickY);
        await Task.Delay(200, cancellationToken).ConfigureAwait(false);

        // Safety: force WhatsApp search focus before typing, so text is not typed in compose.
        WhatsAppKeyboardAutomation.SendFindShortcut(handle);
        await Task.Delay(180, cancellationToken).ConfigureAwait(false);
        WhatsAppKeyboardAutomation.SendSelectAll(handle);
        await Task.Delay(80, cancellationToken).ConfigureAwait(false);
        WhatsAppKeyboardAutomation.SendUnicodeTextPublic(chatName);
        await Task.Delay(AfterSearchDelay, cancellationToken).ConfigureAwait(false);

        // In WhatsApp search, Enter usually opens the top result reliably.
        WhatsAppKeyboardAutomation.SendVirtualKeyPublic(0x0D);
        await Task.Delay(AfterClickDelay, cancellationToken).ConfigureAwait(false);
        var enterResult = await BuildResultAfterActionAsync(handle, chatName, "Search+Enter", requireVerified, options, cancellationToken)
            .ConfigureAwait(false);
        if (enterResult.Success)
            return enterResult;

        // Some WhatsApp builds keep focus in search input; move to results list explicitly.
        // Try Down+Enter a couple of times before using coordinate-based fallbacks.
        for (var i = 0; i < 2; i++)
        {
            WhatsAppKeyboardAutomation.SendVirtualKeyPublic(0x28); // Down
            await Task.Delay(120, cancellationToken).ConfigureAwait(false);
            WhatsAppKeyboardAutomation.SendVirtualKeyPublic(0x0D); // Enter
            await Task.Delay(AfterClickDelay, cancellationToken).ConfigureAwait(false);

            var downEnterResult = await BuildResultAfterActionAsync(
                    handle,
                    chatName,
                    $"Search+DownEnter{i + 1}",
                    requireVerified,
                    options,
                    cancellationToken)
                .ConfigureAwait(false);
            if (downEnterResult.Success)
                return downEnterResult;
        }

        // Prefer OCR-driven click after search text entry, because fixed Y offsets can land on
        // section headers or blank areas (resulting in "search shown but chat not opened").
        var searchScan = await _sidebarScanner
            .ScanAsync(handle, requireForegroundCapture: true, cancellationToken)
            .ConfigureAwait(false);
        var searchMatch = FindMatch(chatName, searchScan.Chats);
        if (searchMatch is not null && HasValidClickCoords(handle, searchMatch))
        {
            var clicked = await TryClickChatRowAsync(handle, searchMatch, requireVerified, options, cancellationToken)
                .ConfigureAwait(false);
            if (clicked.Success)
                return clicked;
        }

        var firstResultX = screenRect.Left + searchRegion.X + searchRegion.Width / 2;
        var candidateYs = new[]
        {
            screenRect.Top + searchRegion.Y + searchRegion.Height + 20,
            screenRect.Top + searchRegion.Y + searchRegion.Height + 44,
            screenRect.Top + searchRegion.Y + searchRegion.Height + Math.Max(24, searchRegion.Height)
        };

        foreach (var candidateY in candidateYs)
        {
            if (!WhatsAppMouseHelper.TryClickWhatsAppWindow(handle, firstResultX, candidateY))
                continue;

            await Task.Delay(AfterClickDelay, cancellationToken).ConfigureAwait(false);
            var candidateResult = await BuildResultAfterActionAsync(
                    handle,
                    chatName,
                    $"Search+ClickY{candidateY - screenRect.Top}",
                    requireVerified,
                    options,
                    cancellationToken)
                .ConfigureAwait(false);
            if (candidateResult.Success)
                return candidateResult;
        }

        WhatsAppKeyboardAutomation.SendVirtualKeyPublic(0x1B);
        return new WhatsAppChatSwitchResult
        {
            Success = false,
            ChatName = chatName,
            Strategy = "Search",
            FailureReason = "Search found group text but could not open conversation from results list."
        };
    }

    private async Task<WhatsAppChatSwitchResult> BuildResultAfterActionAsync(
        long handle,
        string chatName,
        string strategy,
        bool requireVerified,
        WhatsAppChatSwitchOptions options,
        CancellationToken cancellationToken)
    {
        var title = GetActiveTitle(handle);
        if (TitleMatches(chatName, title))
        {
            _logger.LogInformation("[ChatSwitch] Opened {Chat} via {Strategy} (title)", chatName, strategy);
            return BuildSuccess(chatName, strategy, CommunicationWindowParser.ExtractConversationTitle(title, "- WhatsApp"));
        }

        if (await VerifyChatOpenedAsync(handle, chatName, options, cancellationToken).ConfigureAwait(false))
        {
            _logger.LogInformation("[ChatSwitch] Opened {Chat} via {Strategy} (header OCR)", chatName, strategy);
            return BuildSuccess(chatName, $"{strategy}+HeaderOcr", chatName);
        }

        if (!options.MinimalVerification)
        {
            WhatsAppKeyboardAutomation.ScrollChatToBottom(handle);
            await Task.Delay(500, cancellationToken).ConfigureAwait(false);
            if (await VerifyChatOpenedAsync(handle, chatName, options, cancellationToken).ConfigureAwait(false))
            {
                _logger.LogInformation("[ChatSwitch] Opened {Chat} via {Strategy} (header OCR retry)", chatName, strategy);
                return BuildSuccess(chatName, $"{strategy}+HeaderOcr+Retry", chatName);
            }
        }

        _logger.LogWarning(
            "[ChatSwitch] {Chat} via {Strategy} — action completed but header OCR inconclusive (title='{Title}')",
            chatName,
            strategy,
            title);

        if (requireVerified)
        {
            if (options.MinimalVerification &&
                await IsChatOpenAfterSettleAsync(handle, chatName, options, cancellationToken).ConfigureAwait(false))
            {
                _logger.LogInformation("[ChatSwitch] Opened {Chat} via {Strategy} (settled header verify)", chatName, strategy);
                return BuildSuccess(chatName, $"{strategy}+SettledHeader", chatName);
            }

            var active = WhatsAppConversationStateHelper.GetActiveConversationTitle(handle) ?? title;
            return new WhatsAppChatSwitchResult
            {
                Success = false,
                ChatName = chatName,
                Strategy = $"{strategy}+Unverified",
                FailureReason = $"Could not verify '{chatName}' is open (active: '{active}').",
                ActiveConversationTitle = active
            };
        }

        return BuildSuccess(chatName, $"{strategy}+Unverified", chatName);
    }

    private async Task<bool> IsChatOpenAsync(
        long handle,
        string chatName,
        WhatsAppChatSwitchOptions options,
        CancellationToken cancellationToken)
    {
        var title = GetActiveTitle(handle);
        if (TitleMatches(chatName, title))
            return true;

        return await VerifyChatOpenedAsync(handle, chatName, options, cancellationToken).ConfigureAwait(false);
    }

    private async Task<bool> IsChatOpenAfterSettleAsync(
        long handle,
        string chatName,
        WhatsAppChatSwitchOptions options,
        CancellationToken cancellationToken)
    {
        await Task.Delay(AfterActionVerifyDelay, cancellationToken).ConfigureAwait(false);
        return await IsChatOpenAsync(handle, chatName, options, cancellationToken).ConfigureAwait(false);
    }

    private async Task<bool> VerifyChatOpenedAsync(
        long handle,
        string chatName,
        WhatsAppChatSwitchOptions options,
        CancellationToken cancellationToken)
    {
        if (!WhatsAppCaptureHandleResolver.TryGetScreenBounds(handle, out _, out var windowWidth, out var windowHeight))
            return false;

        if (!WhatsAppKeyboardAutomation.FocusWindow(handle))
            return false;

        var headerRegion = _layout.GetRegion(windowWidth, windowHeight, "ChatHeader");
        var headerBytes = await WhatsAppSidebarCaptureHelper
            .CaptureRegionBestEffortAsync(_capture, handle, headerRegion, cancellationToken)
            .ConfigureAwait(false);

        if (headerBytes.Length > 0)
        {
            var headerOcr = await _ocr.ExtractTextAsync(headerBytes, cancellationToken).ConfigureAwait(false);
            if (WhatsAppUnreadChatListParser.ConversationHeaderMatches(headerOcr, windowWidth, windowHeight, chatName))
                return true;

            var headerLine = headerOcr.Text?
                .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .FirstOrDefault(line =>
                    !string.IsNullOrWhiteSpace(line) &&
                    !line.Contains("WhatsApp", StringComparison.OrdinalIgnoreCase)) ?? string.Empty;

            if (VisualChatDetector.ChatNameMatchConfidence(headerLine, chatName) >= 0.7)
                return true;

            if (WhatsAppChatNameRules.ChatNamesMatch(chatName, headerLine))
                return true;
        }

        if (options.MinimalVerification)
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

        return false;
    }

    private static WhatsAppChatSwitchResult BuildSuccess(string chatName, string strategy, string activeTitle) =>
        new()
        {
            Success = true,
            ChatName = chatName,
            Strategy = strategy,
            ActiveConversationTitle = string.IsNullOrWhiteSpace(activeTitle) ? chatName : activeTitle
        };

    private static bool SidebarContainsChat(string chatName, IReadOnlyList<WhatsAppSidebarChatInfo> chats)
    {
        foreach (var chat in chats)
        {
            if (WhatsAppUnreadChatListParser.NamesMatch(chatName, chat.ChatName))
                return true;
        }

        return false;
    }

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

    private static bool HasValidClickCoords(long handle, WhatsAppSidebarChatInfo chat) =>
        chat.ClickScreenX > 0 &&
        chat.ClickScreenY > 0 &&
        WhatsAppConversationStateHelper.IsClickInChatListRegion(handle, chat.ClickScreenX, chat.ClickScreenY);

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
