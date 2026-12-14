using System.Windows.Automation;
using Microsoft.Extensions.Logging;
using WinSpark.Domain.Interfaces.Automation;
using WinSpark.Domain.Interfaces.Connectors;
using WinSpark.Domain.Interfaces.Vision;
using WinSpark.Domain.Models.Connectors;
using WinSpark.Domain.Models.Vision;
using WinSpark.Domain.Utilities;
using WinSpark.Infrastructure.Services.WhatsApp;

namespace WinSpark.Infrastructure.Connectors.WhatsApp;

public sealed record WhatsAppChatOpenResult(
    bool Success,
    string ChatName,
    string Strategy,
    string FailureReason,
    bool ComposeReady,
    int ClickScreenX,
    int ClickScreenY);

/// <summary>
/// UIA-primary chat navigation: grid rows, search results, element click — OCR fallback only when UIA misses.
/// </summary>
public sealed class WhatsAppChatNavigationService
{
    private readonly IAutomationThreadManager _staManager;
    private readonly IWhatsAppSidebarScanner _sidebarScanner;
    private readonly IWhatsAppChatSwitcher _chatSwitcher;
    private readonly IWindowVisualCaptureService _capture;
    private readonly IOcrService _ocr;
    private readonly IWhatsAppVisualLayoutService _layout;
    private readonly ILogger<WhatsAppChatNavigationService> _logger;

    public WhatsAppChatNavigationService(
        IAutomationThreadManager staManager,
        IWhatsAppSidebarScanner sidebarScanner,
        IWhatsAppChatSwitcher chatSwitcher,
        IWindowVisualCaptureService capture,
        IOcrService ocr,
        IWhatsAppVisualLayoutService layout,
        ILogger<WhatsAppChatNavigationService> logger)
    {
        _staManager = staManager;
        _sidebarScanner = sidebarScanner;
        _chatSwitcher = chatSwitcher;
        _capture = capture;
        _ocr = ocr;
        _layout = layout;
        _logger = logger;
    }

    public async Task<IReadOnlyList<WhatsAppSidebarChatInfo>> ListRecentChatsAsync(
        long windowHandle,
        CancellationToken cancellationToken = default)
    {
        if (windowHandle <= 0)
            return [];

        return await ListAllVisibleChatsAsync(windowHandle, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Read-only sidebar scan for Refresh picker — no clicks that open chats or search.
    /// </summary>
    public async Task<IReadOnlyList<WhatsAppSidebarChatInfo>> ListAllVisibleChatsAsync(
        long windowHandle,
        CancellationToken cancellationToken = default)
    {
        if (windowHandle <= 0)
            return [];

        if (!await WhatsAppForegroundHelper.EnsureWhatsAppForegroundAsync(windowHandle, cancellationToken)
                .ConfigureAwait(false))
            return [];

        await _staManager.InvokeAsync(
            () =>
            {
                WhatsAppSearchUiHelper.ClearToFullChatList(windowHandle);
                return true;
            },
            cancellationToken).ConfigureAwait(false);

        await WhatsAppSidebarCaptureHelper.WaitForRenderAsync(cancellationToken).ConfigureAwait(false);
        await Task.Delay(650, cancellationToken).ConfigureAwait(false);

        var merged = new Dictionary<string, WhatsAppSidebarChatInfo>(StringComparer.OrdinalIgnoreCase);

        var uiaRows = await _staManager.InvokeAsync(
            () => ListRecentChatsSync(windowHandle),
            cancellationToken).ConfigureAwait(false);
        foreach (var row in uiaRows)
            MergePickableChat(merged, row);

        foreach (var row in await CaptureVisibleChatsFromOcrAsync(windowHandle, cancellationToken).ConfigureAwait(false))
            MergePickableChat(merged, row);

        _logger.LogInformation("[ChatNav] Refresh picker merged {Count} chat(s)", merged.Count);
        return merged.Values.OrderBy(c => c.ChatName, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static void MergePickableChat(
        Dictionary<string, WhatsAppSidebarChatInfo> merged,
        WhatsAppSidebarChatInfo row)
    {
        var key = WhatsAppChatNameRules.SanitizePickableChatName(row.ChatName);
        if (!WhatsAppChatNameRules.IsPickableChatName(key))
            return;

        var incoming = new WhatsAppSidebarChatInfo
        {
            ChatName = key,
            UnreadCount = row.UnreadCount,
            ClickScreenX = row.ClickScreenX,
            ClickScreenY = row.ClickScreenY
        };

        var existingKey = WhatsAppChatNameRules.FindPickableMergeKey(merged.Keys, key);
        if (existingKey is null)
        {
            merged[key] = incoming;
            return;
        }

        var mergedRow = WhatsAppChatNameRules.MergePickableChatInfo(merged[existingKey], incoming);
        var mergedName = WhatsAppChatNameRules.SanitizePickableChatName(mergedRow.ChatName);
        if (!WhatsAppChatNameRules.IsPickableChatName(mergedName))
            return;

        mergedRow = new WhatsAppSidebarChatInfo
        {
            ChatName = mergedName,
            UnreadCount = mergedRow.UnreadCount,
            ClickScreenX = mergedRow.ClickScreenX,
            ClickScreenY = mergedRow.ClickScreenY
        };
        if (!string.Equals(existingKey, mergedRow.ChatName, StringComparison.OrdinalIgnoreCase))
            merged.Remove(existingKey);

        merged[mergedRow.ChatName.Trim()] = mergedRow;
    }

    private async Task<IReadOnlyList<WhatsAppSidebarChatInfo>> CaptureVisibleChatsFromOcrAsync(
        long windowHandle,
        CancellationToken cancellationToken)
    {
        var rows = new List<WhatsAppSidebarChatInfo>();

        if (_sidebarScanner is WhatsAppSidebarScanner scanner)
        {
            var (ocr, region, screenRect) = await scanner
                .CaptureVisibleChatListAsync(windowHandle, cancellationToken, restoreForeground: false)
                .ConfigureAwait(false);

            if (ocr.Success)
            {
                var parsed = WhatsAppUnreadChatListParser.ParseVisibleChatRows(ocr, region.Width, region.Height);
                _logger.LogInformation("[ChatNav] ChatList OCR picker rows={Count}", parsed.Count);
                foreach (var chat in parsed)
                {
                    if (!WhatsAppChatNameRules.IsPickableChatName(chat.ChatName))
                        continue;

                    rows.Add(new WhatsAppSidebarChatInfo
                    {
                        ChatName = chat.ChatName.Trim(),
                        UnreadCount = chat.UnreadCount,
                        ClickScreenX = screenRect.Left + region.X + chat.ClickRegionX,
                        ClickScreenY = screenRect.Top + region.Y + chat.ClickRegionY
                    });
                }
            }
        }

        if (WhatsAppCaptureHandleResolver.TryGetScreenBounds(
                windowHandle,
                out var screenRect2,
                out var windowWidth,
                out var windowHeight))
        {
            var leftPanelRegion = CaptureRegion.FromRelative(windowWidth, windowHeight, 0.0, 0.0, 0.32, 1.0);
            var bytes = await WhatsAppSidebarCaptureHelper
                .CaptureRegionBestEffortAsync(_capture, windowHandle, leftPanelRegion, cancellationToken)
                .ConfigureAwait(false);
            if (bytes.Length > 0)
            {
                var leftOcr = WhatsAppUnreadChatListParser.NormalizeOcrResult(
                    await _ocr.ExtractTextAsync(bytes, cancellationToken).ConfigureAwait(false));
                if (leftOcr.Success)
                {
                    var leftParsed = WhatsAppUnreadChatListParser.ParseVisibleChatRows(
                        leftOcr, leftPanelRegion.Width, leftPanelRegion.Height);
                    _logger.LogInformation("[ChatNav] LeftPanel OCR picker rows={Count}", leftParsed.Count);
                    foreach (var chat in leftParsed)
                    {
                        if (!WhatsAppChatNameRules.IsPickableChatName(chat.ChatName))
                            continue;

                        rows.Add(new WhatsAppSidebarChatInfo
                        {
                            ChatName = chat.ChatName.Trim(),
                            UnreadCount = chat.UnreadCount,
                            ClickScreenX = screenRect2.Left + leftPanelRegion.X + chat.ClickRegionX,
                            ClickScreenY = screenRect2.Top + leftPanelRegion.Y + chat.ClickRegionY
                        });
                    }
                }
            }
        }

        if (rows.Count >= 3)
            return DeduplicatePickableRows(rows);

        if (!WhatsAppCaptureHandleResolver.TryGetScreenBounds(windowHandle, out var fullScreenRect, out var fullWidth, out var fullHeight))
            return DeduplicatePickableRows(rows);

        var fullSnap = await WhatsAppFullWindowScreenOcr.CaptureAsync(_capture, _ocr, windowHandle, cancellationToken)
            .ConfigureAwait(false);
        if (fullSnap is null)
            return DeduplicatePickableRows(rows);

        var fullParsed = WhatsAppUnreadChatListParser.ParseVisibleChatRows(
            fullSnap.Ocr, fullSnap.Width, fullSnap.Height, fullWindowLayout: true);
        _logger.LogInformation("[ChatNav] FullWindow OCR picker rows={Count}", fullParsed.Count);
        foreach (var chat in fullParsed)
        {
            if (!WhatsAppChatNameRules.IsPickableChatName(chat.ChatName))
                continue;

            rows.Add(new WhatsAppSidebarChatInfo
            {
                ChatName = chat.ChatName.Trim(),
                UnreadCount = chat.UnreadCount,
                ClickScreenX = fullScreenRect.Left + chat.ClickRegionX,
                ClickScreenY = fullScreenRect.Top + chat.ClickRegionY
            });
        }

        return DeduplicatePickableRows(rows);
    }

    private static List<WhatsAppSidebarChatInfo> DeduplicatePickableRows(IReadOnlyList<WhatsAppSidebarChatInfo> rows)
    {
        var merged = new Dictionary<string, WhatsAppSidebarChatInfo>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in rows)
            MergePickableChat(merged, row);

        return merged.Values
            .OrderBy(r => r.ChatName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <param name="requireVerifiedOpen">
    /// Verify binding passes <c>true</c> (confirm the exact chat via header before saving).
    /// Sending passes <c>false</c> — the switcher returns on first open (fast), and the send
    /// path guards wrong-chat + trusts paste+Enter (proven "trust keyboard delivery").
    /// </param>
    public async Task<WhatsAppChatOpenResult> OpenChatByNameAsync(
        long windowHandle,
        string chatName,
        int trustedClickScreenX = 0,
        int trustedClickScreenY = 0,
        bool requireVerifiedOpen = true,
        CancellationToken cancellationToken = default)
    {
        if (windowHandle <= 0 || string.IsNullOrWhiteSpace(chatName))
        {
            return new WhatsAppChatOpenResult(
                false,
                chatName ?? string.Empty,
                "Invalid",
                "Chat name or WhatsApp handle is invalid.",
                false,
                0,
                0);
        }

        if (!await WhatsAppForegroundHelper.EnsureWhatsAppForegroundAsync(windowHandle, cancellationToken)
                .ConfigureAwait(false))
        {
            return new WhatsAppChatOpenResult(
                false,
                chatName,
                "Foreground",
                "Could not bring WhatsApp to the foreground — close overlapping windows and try again.",
                false,
                0,
                0);
        }

        _logger.LogInformation("[ChatNav] Opening '{Chat}' via ChatSwitcher (trusted={Trusted})",
            chatName,
            trustedClickScreenX > 0 && trustedClickScreenY > 0);

        // Verified-open is the reliable gate (header/title match; the ambiguous
        // top-band match is already compose-gated inside VerifyChatOpenedAsync).
        // Compose detection on WhatsApp WebView2 is unreliable, so it is NOT a
        // hard gate here — a verified-open chat is treated as typable.
        var switchOptions = new WhatsAppChatSwitchOptions
        {
            TrustedClickScreenX = trustedClickScreenX,
            TrustedClickScreenY = trustedClickScreenY,
            RequireVerifiedChatOpen = requireVerifiedOpen,
            // Send (requireVerifiedOpen:false) uses fast header-crop verification and
            // trusts paste+Enter — avoids minutes of scroll + full-window OCR retries.
            MinimalVerification = !requireVerifiedOpen,
            SuppressForegroundRestore = true
        };

        var switched = await _chatSwitcher
            .SwitchToChatAsync(chatName, windowHandle, switchOptions, cancellationToken)
            .ConfigureAwait(false);

        var strategy = switched.Strategy ?? "ChatSwitch";
        // Prefer the row coords the switcher actually clicked (search rows) so the next
        // reopen can use the fast sidebar-click path instead of another search pass.
        var clickX = switched.ClickScreenX > 0 ? switched.ClickScreenX : trustedClickScreenX;
        var clickY = switched.ClickScreenY > 0 ? switched.ClickScreenY : trustedClickScreenY;

        if (!switched.Success)
        {
            // Last resort: navigation reported failure but the conversation gate may still
            // see the target on screen (WebView2 OCR/UIA is flaky). Uses the single gate.
            if (requireVerifiedOpen &&
                await WhatsAppConversationGate
                    .IsTargetOpenAsync(windowHandle, chatName, _capture, _ocr, _layout, cancellationToken)
                    .ConfigureAwait(false))
            {
                _logger.LogInformation(
                    "[ChatNav] '{Chat}' accepted on-screen after switch reported failure (gate)",
                    chatName);
                return new WhatsAppChatOpenResult(
                    true,
                    chatName,
                    $"{strategy}+AcceptedOnScreen",
                    string.Empty,
                    true,
                    clickX,
                    clickY);
            }

            return new WhatsAppChatOpenResult(
                false,
                chatName,
                strategy == "ChatSwitch" ? "SwitchFailed" : strategy,
                string.IsNullOrWhiteSpace(switched.FailureReason)
                    ? WhatsAppChatOpenFailureMessages.CouldNotOpenThread(chatName)
                    : switched.FailureReason,
                false,
                clickX,
                clickY);
        }

        await WhatsAppForegroundHelper.EnsureWhatsAppForegroundAsync(windowHandle, cancellationToken)
            .ConfigureAwait(false);

        var composeReady = await WhatsAppComposeDetector
            .HasComposeReadyAsync(windowHandle, _capture, _ocr, _layout, cancellationToken)
            .ConfigureAwait(false);

        // Search often highlights the row without opening the thread — a single
        // Enter opens the selected Chats row when compose has not appeared yet.
        if (!composeReady && strategy.StartsWith("Search", StringComparison.OrdinalIgnoreCase))
        {
            _logger.LogInformation("[ChatNav] '{Chat}' search opened but compose missing — Enter recovery", chatName);
            await _staManager.InvokeAsync(
                () =>
                {
                    if (WhatsAppKeyboardAutomation.FocusWindow(windowHandle))
                    {
                        WhatsAppKeyboardAutomation.SendVirtualKeyPublic(0x0D);
                        Thread.Sleep(400);
                    }

                    return true;
                },
                cancellationToken).ConfigureAwait(false);

            composeReady = await WhatsAppComposeDetector
                .HasComposeReadyAsync(windowHandle, _capture, _ocr, _layout, cancellationToken)
                .ConfigureAwait(false);
        }

        // Dismiss the search overlay and focus compose so the next paste lands in
        // the message box. Done for every verified-open chat, not only when compose
        // was detected (WebView2 may not expose compose to UIA/OCR immediately).
        await _staManager.InvokeAsync(
            () =>
            {
                WhatsAppKeyboardAutomation.DismissSearchPanel(windowHandle);
                WhatsAppKeyboardAutomation.FocusComposeAreaForFetchRelay(windowHandle);
                return true;
            },
            cancellationToken).ConfigureAwait(false);

        await Task.Delay(200, cancellationToken).ConfigureAwait(false);

        if (!composeReady)
        {
            _logger.LogInformation(
                "[ChatNav] '{Chat}' verified open via '{Strategy}' — compose not yet detected (best-effort, paste will confirm)",
                chatName,
                strategy);
        }

        return new WhatsAppChatOpenResult(
            true,
            chatName,
            strategy,
            string.Empty,
            composeReady,
            clickX,
            clickY);
    }

    private static IReadOnlyList<WhatsAppSidebarChatInfo> ListRecentChatsSync(long windowHandle)
    {
        var rows = new List<WhatsAppSidebarChatInfo>();
        var boundsHandle = WhatsAppCaptureHandleResolver.ResolveCaptureBoundsHandle(windowHandle);
        if (boundsHandle <= 0)
            boundsHandle = windowHandle;

        try
        {
            var root = AutomationElement.FromHandle(new IntPtr(boundsHandle));
            if (root is null)
                return rows;

            foreach (var (name, x, y) in EnumerateChatGridRows(root))
            {
                if (!WhatsAppChatNameRules.IsPickableChatName(name))
                    continue;

                rows.Add(new WhatsAppSidebarChatInfo
                {
                    ChatName = name.Trim(),
                    ClickScreenX = x,
                    ClickScreenY = y
                });
            }

            foreach (var row in WhatsAppChatListUiAutomation.ExtractChatListRowsForMerge(windowHandle))
            {
                if (!WhatsAppChatNameRules.IsPickableChatName(row.ChatName))
                    continue;

                rows.Add(new WhatsAppSidebarChatInfo
                {
                    ChatName = row.ChatName.Trim(),
                    ClickScreenX = row.ClickScreenX,
                    ClickScreenY = row.ClickScreenY,
                    UnreadCount = row.UnreadCount
                });
            }
        }
        catch
        {
            /* WebView may reject UIA */
        }

        return DeduplicateByName(rows);
    }

    private static IEnumerable<(string Name, int X, int Y)> EnumerateChatGridRows(AutomationElement root)
    {
        foreach (var grid in FindElementsByName(root, "Chat list"))
        {
            if (!TryGetGridPattern(grid, out var gridPattern))
                continue;

            for (var row = 0; row < gridPattern.Current.RowCount; row++)
            {
                AutomationElement? item;
                try
                {
                    item = gridPattern.GetItem(row, 0);
                }
                catch
                {
                    continue;
                }

                if (item is null)
                    continue;

                var name = WhatsAppChatListUiAutomation.ResolveBestPickableLabel(item);
                if (string.IsNullOrWhiteSpace(name))
                    name = SafeName(item);
                if (string.IsNullOrWhiteSpace(name))
                    continue;

                var (x, y) = GetClickPoint(0, item);
                yield return (name, x, y);
            }
        }
    }

    private static (int X, int Y) GetClickPoint(long windowHandle, AutomationElement element)
    {
        var rect = element.Current.BoundingRectangle;
        var x = (int)Math.Round(rect.X + Math.Min(72, Math.Max(36, rect.Width * 0.18)));
        var y = (int)Math.Round(rect.Y + rect.Height / 2.0);
        return (x, y);
    }

    private static bool TryGetGridPattern(AutomationElement element, out GridPattern pattern)
    {
        pattern = null!;
        try
        {
            if (element.TryGetCurrentPattern(GridPattern.Pattern, out var obj) && obj is GridPattern grid)
            {
                pattern = grid;
                return true;
            }
        }
        catch
        {
            /* ignore */
        }

        return false;
    }

    private static List<AutomationElement> FindElementsByName(AutomationElement root, string nameFragment)
    {
        var results = new List<AutomationElement>();
        var queue = new Queue<(AutomationElement Element, int Depth)>();
        queue.Enqueue((root, 0));

        while (queue.Count > 0)
        {
            var (element, depth) = queue.Dequeue();
            if (depth > 28)
                continue;

            var name = SafeName(element);
            if (!string.IsNullOrWhiteSpace(name) &&
                name.Contains(nameFragment, StringComparison.OrdinalIgnoreCase))
            {
                results.Add(element);
            }

            AutomationElementCollection? children = null;
            try
            {
                children = element.FindAll(TreeScope.Children, Condition.TrueCondition);
            }
            catch
            {
                continue;
            }

            if (children is null)
                continue;

            foreach (AutomationElement child in children)
                queue.Enqueue((child, depth + 1));
        }

        return results;
    }

    private static string SafeName(AutomationElement element)
    {
        try
        {
            return element.Current.Name?.Trim() ?? string.Empty;
        }
        catch
        {
            return string.Empty;
        }
    }

    private static List<WhatsAppSidebarChatInfo> DeduplicateByName(IReadOnlyList<WhatsAppSidebarChatInfo> rows)
    {
        var merged = new Dictionary<string, WhatsAppSidebarChatInfo>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in rows)
        {
            var key = row.ChatName.Trim();
            var existingKey = WhatsAppChatNameRules.FindPickableMergeKey(merged.Keys, key);
            if (existingKey is null)
            {
                merged[key] = row;
                continue;
            }

            var mergedRow = WhatsAppChatNameRules.MergePickableChatInfo(merged[existingKey], row);
            if (!string.Equals(existingKey, mergedRow.ChatName, StringComparison.OrdinalIgnoreCase))
                merged.Remove(existingKey);

            merged[mergedRow.ChatName.Trim()] = mergedRow;
        }

        return merged.Values
            .OrderBy(r => r.ChatName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }
}

internal static class WhatsAppChatOpenFailureMessages
{
    public static string SearchFoundButThreadNotOpen(string chatName) =>
        $"Found '{chatName}' in WhatsApp search but the conversation did not open — check the exact name or unarchive the chat.";

    public static string CouldNotOpenThread(string chatName) =>
        $"Could not open '{chatName}' in WhatsApp — verify the exact chat name or use Refresh chats to pick from the list.";

    public static string ComposeNotReadyForSend(string chatName) =>
        SearchFoundButThreadNotOpen(chatName);

    /// <summary>
    /// ConfirmOpen saw compose ready but right-pane header OCR stayed empty (common on Dark theme).
    /// </summary>
    public static string HeaderOcrUnreadable(string chatName) =>
        $"Could not confirm '{chatName}' on screen — conversation header OCR stayed empty " +
        "(common on WhatsApp Dark theme). Switch WhatsApp to Light theme, or keep the chat open and retry.";
}
