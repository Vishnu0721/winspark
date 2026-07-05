using System.Diagnostics;
using System.Text;

using Microsoft.Extensions.Logging;

using WinSpark.Domain.Interfaces.Connectors;

using WinSpark.Domain.Interfaces.Engines;

using WinSpark.Domain.Interfaces.Vision;

using WinSpark.Domain.Models.Connectors;

using WinSpark.Domain.Models.Vision;

using WinSpark.Domain.Utilities;

using WinSpark.Infrastructure.Native;

using WinSpark.AI.Agents.Communication;
using WinSpark.Infrastructure.Services.WhatsApp;
using WinSpark.Infrastructure.Vision;



namespace WinSpark.Infrastructure.Connectors.WhatsApp;



public sealed class WhatsAppSidebarScanner : IWhatsAppSidebarScanner

{

    private static readonly TimeSpan CacheTtl = TimeSpan.FromSeconds(90);

    private static readonly TimeSpan LastGoodTtl = TimeSpan.FromMinutes(5);

    private static readonly object CacheLock = new();

    private static WhatsAppSidebarScanResult? _cachedResult;

    private static long _cachedHandle;

    private static DateTime _cachedUtc = DateTime.MinValue;

    private static WhatsAppSidebarScanResult? _lastGoodResult;

    private static long _lastGoodHandle;

    private static DateTime _lastGoodUtc = DateTime.MinValue;



    private readonly SemaphoreSlim _focusScanLock = new(1, 1);



    private readonly IWindowDiscoveryEngine _discoveryEngine;

    private readonly INotificationMonitorConnector _notificationMonitor;

    private readonly IWindowVisualCaptureService _capture;

    private readonly IOcrService _ocr;

    private readonly IWhatsAppVisualLayoutService _layout;

    private readonly ILogger<WhatsAppSidebarScanner> _logger;



    public WhatsAppSidebarScanner(

        IWindowDiscoveryEngine discoveryEngine,

        INotificationMonitorConnector notificationMonitor,

        IWindowVisualCaptureService capture,

        IOcrService ocr,

        IWhatsAppVisualLayoutService layout,

        ILogger<WhatsAppSidebarScanner> logger)

    {

        _discoveryEngine = discoveryEngine;

        _notificationMonitor = notificationMonitor;

        _capture = capture;

        _ocr = ocr;

        _layout = layout;

        _logger = logger;

    }



    public long ResolveWhatsAppHandle(long? preferredHandle = null) =>
        ResolveHandleFromDiscovery(preferredHandle);

    public int EstimateUnreadFromNotifications() =>
        _notificationMonitor.EstimateWhatsAppUnread();

    public async Task<WhatsAppSidebarScanResult> ScanAsync(

        long? windowHandle = null,

        bool requireForegroundCapture = false,

        CancellationToken cancellationToken = default)

    {

        try

        {

            var handle = ResolveHandleFromDiscovery(windowHandle);

            if (handle <= 0)

            {

                return new WhatsAppSidebarScanResult

                {

                    Success = false,

                    FailureReason = "WhatsApp window not found — open WhatsApp Desktop."

                };

            }



            if (!requireForegroundCapture)

            {

                if (TryGetCached(handle, out var cached))

                    return cached;



                if (TryGetLastGood(handle, out var lastGood))

                    return lastGood;



                return BuildNotificationFallback(handle);

            }



            if (!await _focusScanLock.WaitAsync(0, cancellationToken).ConfigureAwait(false))

            {

                if (TryGetCached(handle, out var busyCached))

                    return busyCached;



                await _focusScanLock.WaitAsync(cancellationToken).ConfigureAwait(false);

            }



            try

            {

                var result = await ScanWithForegroundAsync(handle, cancellationToken).ConfigureAwait(false);

                if (IsGoodResult(result))

                    StoreCache(handle, result);



                return result;

            }

            finally

            {

                _focusScanLock.Release();

            }

        }

        catch (Exception ex)

        {

            _logger.LogWarning(ex, "WhatsApp sidebar scan failed");

            return new WhatsAppSidebarScanResult

            {

                Success = false,

                FailureReason = ex.Message

            };

        }

    }



    internal async Task<(OcrExtractionResult Ocr, CaptureRegion Region, NativeMethods.RECT ScreenRect)> CaptureVisibleChatListAsync(

        long handle,

        CancellationToken cancellationToken,

        bool restoreForeground = true)

    {

        if (!WhatsAppCaptureHandleResolver.TryGetScreenBounds(handle, out var screenRect, out var windowWidth, out var windowHeight))

            return (new OcrExtractionResult { Success = false }, new CaptureRegion(), default);



        var previousForeground = WhatsAppForegroundHelper.CaptureForegroundHandle();

        try

        {

            await WhatsAppSidebarCaptureHelper.EnsureWhatsAppForegroundAsync(handle, cancellationToken).ConfigureAwait(false);

            await WhatsAppSidebarCaptureHelper.WaitForRenderAsync(cancellationToken).ConfigureAwait(false);



            var chatListRegion = _layout.GetRegion(windowWidth, windowHeight, "ChatList");

            var ocr = await CaptureAndOcrAsync(handle, chatListRegion, "ChatListSwitch", cancellationToken).ConfigureAwait(false);

            return (ocr, chatListRegion, screenRect);

        }

        finally

        {

            if (restoreForeground)

                WhatsAppForegroundHelper.TryRestoreForeground(previousForeground);

        }

    }



    private async Task<WhatsAppSidebarScanResult> ScanWithForegroundAsync(long handle, CancellationToken cancellationToken)
    {
        if (!WhatsAppCaptureHandleResolver.IsResolvableHandle(handle))
        {
            return new WhatsAppSidebarScanResult
            {
                Success = false,
                FailureReason = "WhatsApp window not found — open WhatsApp Desktop."
            };
        }

        var previousForeground = WhatsAppForegroundHelper.CaptureForegroundHandle();
        var winSparkHandle = WhatsAppForegroundHelper.CaptureWinSparkRestoreHandle();
        string? diagnosticImagePath = null;

        try
        {
            var focused = await WhatsAppSidebarCaptureHelper.EnsureWhatsAppForegroundAsync(handle, cancellationToken)
                .ConfigureAwait(false);

            if (!focused)
                _logger.LogWarning("[SidebarScan] Could not focus WhatsApp handle={Handle}", handle);

            await WhatsAppSidebarCaptureHelper.WaitForRenderAsync(cancellationToken).ConfigureAwait(false);

            if (!WhatsAppCaptureHandleResolver.TryGetScreenBounds(handle, out var screenRect, out var windowWidth, out var windowHeight))
            {
                return new WhatsAppSidebarScanResult
                {
                    Success = false,
                    FailureReason = "Could not read WhatsApp window bounds — restore WhatsApp from the taskbar and Refresh again."
                };
            }



            var (fullBytes, _) = await WhatsAppSidebarCaptureHelper

                .CaptureFullWindowScreenAsync(_capture, handle, cancellationToken)

                .ConfigureAwait(false);

            diagnosticImagePath = WhatsAppSidebarCaptureHelper.SaveDiagnosticCapture(fullBytes, handle, "FullWindow");

            var openChat = TryGetConversationTitleFromWindow(handle);
            var titleUnread = CommunicationWindowParser.ExtractUnreadCount(GetWindowTitle(handle));

            // Tier 1 — UIA chat list (read-only, no capture required)
            var uiaChildDebug = WhatsAppChatListUiAutomation.BuildListItemChildDebugLog(handle);
            foreach (var debugLine in uiaChildDebug.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                _logger.LogInformation("[SidebarScan] {DebugLine}", debugLine);

            var uiaRows = WhatsAppChatListUiAutomation.ExtractUnreadChatsFromList(handle);
            var uiaMergeRows = WhatsAppChatListUiAutomation.ExtractChatListRowsForMerge(handle);
            _logger.LogInformation(
                "[SidebarScan] UIA unread rows={UnreadCount} merge rows={MergeCount} handle={Handle}",
                uiaRows.Count,
                uiaMergeRows.Count,
                handle);

            // Tier 2 — left panel OCR (30% crop)
            var leftPanelRegion = CaptureRegion.FromRelative(windowWidth, windowHeight, 0.0, 0.0, 0.30, 1.0);
            var leftPanelOcrRaw = await CaptureAndOcrAsync(handle, leftPanelRegion, "LeftPanel30", cancellationToken)
                .ConfigureAwait(false);
            var leftPanelOcr = WhatsAppUnreadChatListParser.ShiftOcrToWindowCoordinates(
                leftPanelOcrRaw,
                leftPanelRegion.X,
                leftPanelRegion.Y);

            // Tier 3 — green badge validation on full window capture
            IReadOnlyList<WhatsAppGreenBadgeHit> greenBadges = [];
            if (fullBytes.Length > 0 && SidebarCaptureQuality.HasUsableCapture(fullBytes))
            {
                var greenScan = WhatsAppGreenBadgeDetector.Scan(fullBytes, windowWidth, windowHeight);
                var rawBadges = greenScan.ChatListBadges.ToList();
                var navHits = greenScan.NavBadge is not null ? new List<WhatsAppGreenBadgeHit> { greenScan.NavBadge } : [];
                await EnrichGreenBadgeCountsAsync(fullBytes, navHits.Concat(rawBadges).ToList(), cancellationToken)
                    .ConfigureAwait(false);
                greenBadges = ConfirmGreenChatBadges(rawBadges, leftPanelOcr, windowWidth, windowHeight);
                if (greenBadges.Count == 0 && rawBadges.Count > 0)
                {
                    greenBadges = rawBadges
                        .Select(b =>
                        {
                            if (b.UnreadCount <= 0)
                                b.UnreadCount = 1;
                            return b;
                        })
                        .ToList();
                }

                var ocrNavBadge = WhatsAppUnreadChatListParser.HasRecognizedContent(leftPanelOcr)
                    ? WhatsAppUnreadChatListParser.ParseNavBadge(leftPanelOcr, windowWidth, windowHeight)
                    : 0;
                var navBadgeHint = Math.Max(
                    Math.Max(greenScan.NavBadge?.UnreadCount ?? greenScan.NavUnreadChatCount, ocrNavBadge),
                    titleUnread);

                var ocrSummary = WhatsAppUnreadChatListParser.ParseFullWindow(
                    leftPanelOcr,
                    windowWidth,
                    windowHeight,
                    greenBadges,
                    navBadgeHint,
                    openChat);

                var bestResult = WhatsAppUnreadChatScanComposer.Compose(
                    uiaRows,
                    ocrSummary,
                    greenBadges,
                    screenRect,
                    windowWidth,
                    windowHeight,
                    openChat,
                    navBadgeHint,
                    focused,
                    "TieredScan",
                    leftPanelOcr.Text ?? string.Empty,
                    diagnosticImagePath,
                    uiaMergeRows);

                if (bestResult.Chats.Count == 0)
                    bestResult = await TryChatListRegionFallbackAsync(
                        handle,
                        screenRect,
                        windowWidth,
                        windowHeight,
                        uiaRows,
                        uiaMergeRows,
                        openChat,
                        navBadgeHint,
                        focused,
                        greenBadges,
                        diagnosticImagePath,
                        cancellationToken).ConfigureAwait(false);

                if (!IsGoodResult(bestResult))
                {
                    var estimate = _notificationMonitor.EstimateWhatsAppUnread();
                    if (estimate > 0 && bestResult.Chats.Count == 0 && bestResult.UnreadChatCount == 0)
                    {
                        bestResult = new WhatsAppSidebarScanResult
                        {
                            Success = true,
                            UnreadChatCount = Math.Max(estimate, titleUnread),
                            Chats = bestResult.Chats,
                            Source = $"{bestResult.Source}+NotificationEstimate",
                            RawOcrText = bestResult.RawOcrText,
                            FocusVerified = focused,
                            DiagnosticImagePath = diagnosticImagePath,
                            FailureReason = $"Detected {estimate} unread from notifications — chat names not visible."
                        };
                    }
                    else if (string.IsNullOrWhiteSpace(bestResult.FailureReason))
                    {
                        bestResult = new WhatsAppSidebarScanResult
                        {
                            Success = bestResult.Success,
                            UnreadChatCount = bestResult.UnreadChatCount,
                            Chats = bestResult.Chats,
                            Source = bestResult.Source,
                            RawOcrText = bestResult.RawOcrText,
                            FocusVerified = focused,
                            DiagnosticImagePath = diagnosticImagePath,
                            FailureReason = BuildDetailedFailure(bestResult, focused, diagnosticImagePath)
                        };
                    }
                }

                return EnrichResultWithFallbackChats(
                    bestResult,
                    handle,
                    leftPanelOcr,
                    windowWidth,
                    windowHeight,
                    screenRect);
            }

            // Capture unusable — UIA-only fallback
            if (uiaRows.Count > 0)
            {
                var uiaOnly = WhatsAppUnreadChatScanComposer.Compose(
                    uiaRows,
                    WhatsAppUnreadChatSummary.Empty,
                    [],
                    screenRect,
                    windowWidth,
                    windowHeight,
                    openChat,
                    titleUnread,
                    focused,
                    "TieredScan+UIAOnly",
                    string.Empty,
                    diagnosticImagePath,
                    uiaMergeRows);

                return EnrichResultWithFallbackChats(
                    uiaOnly,
                    handle,
                    leftPanelOcr,
                    windowWidth,
                    windowHeight,
                    screenRect);
            }

            // Last resort — left-panel OCR without green badge confirmation
            var fallbackNavBadge = WhatsAppUnreadChatListParser.HasRecognizedContent(leftPanelOcr)
                ? WhatsAppUnreadChatListParser.ParseNavBadge(leftPanelOcr, windowWidth, windowHeight)
                : 0;
            var fallbackNavHint = Math.Max(fallbackNavBadge, titleUnread);
            var fallbackOcrSummary = WhatsAppUnreadChatListParser.ParseFullWindow(
                leftPanelOcr,
                windowWidth,
                windowHeight,
                visualBadges: null,
                navBadgeHint: fallbackNavHint,
                openChatName: openChat);

            var fallbackResult = WhatsAppUnreadChatScanComposer.Compose(
                uiaRows,
                fallbackOcrSummary,
                [],
                screenRect,
                windowWidth,
                windowHeight,
                openChat,
                fallbackNavHint,
                focused,
                "TieredScan+OCRFallback",
                leftPanelOcr.Text ?? string.Empty,
                diagnosticImagePath,
                uiaMergeRows);

            if (!IsGoodResult(fallbackResult))
            {
                var estimate = _notificationMonitor.EstimateWhatsAppUnread();
                if (estimate > 0 &&
                    fallbackResult.Chats.Count == 0 &&
                    fallbackResult.UnreadChatCount == 0)
                {
                    fallbackResult = new WhatsAppSidebarScanResult
                    {
                        Success = true,
                        UnreadChatCount = Math.Max(estimate, titleUnread),
                        Chats = fallbackResult.Chats,
                        Source = $"{fallbackResult.Source}+NotificationEstimate",
                        RawOcrText = fallbackResult.RawOcrText,
                        FocusVerified = focused,
                        DiagnosticImagePath = diagnosticImagePath,
                        FailureReason = $"Detected {estimate} unread from notifications — chat names not visible."
                    };
                }
                else if (string.IsNullOrWhiteSpace(fallbackResult.FailureReason))
                {
                    fallbackResult = new WhatsAppSidebarScanResult
                    {
                        Success = fallbackResult.Success,
                        UnreadChatCount = fallbackResult.UnreadChatCount,
                        Chats = fallbackResult.Chats,
                        Source = fallbackResult.Source,
                        RawOcrText = fallbackResult.RawOcrText,
                        FocusVerified = focused,
                        DiagnosticImagePath = diagnosticImagePath,
                        FailureReason = focused
                            ? "Could not capture WhatsApp window — keep chat list visible and try again."
                            : BuildDetailedFailure(fallbackResult, focused, diagnosticImagePath)
                    };
                }
            }

            return EnrichResultWithFallbackChats(
                fallbackResult,
                handle,
                leftPanelOcr,
                windowWidth,
                windowHeight,
                screenRect);

        }

        finally

        {

            WhatsAppForegroundHelper.RestoreWinSparkAfterBriefCapture(winSparkHandle, previousForeground);

        }

    }



    private static string BuildDetailedFailure(WhatsAppSidebarScanResult result, bool focused, string? imagePath)

    {

        var ocrLen = result.RawOcrText.Length;

        if (ocrLen == 0)

        {

            return focused

                ? "Sidebar capture was blank — open WhatsApp with the chat list visible (not a single full-screen chat)."

                : "Could not focus WhatsApp for OCR — click WhatsApp once, then Refresh incoming list.";

        }



        return $"OCR read {ocrLen} chars but no unread rows matched — ensure green badges are visible in the chat list. Capture: {imagePath ?? "n/a"}";

    }



    private WhatsAppSidebarScanResult EnrichResultWithFallbackChats(
        WhatsAppSidebarScanResult result,
        long handle,
        OcrExtractionResult? fullWindowOcr,
        int windowWidth,
        int windowHeight,
        NativeMethods.RECT screenRect)
    {
        // Never substitute the open conversation for sidebar unread rows.
        return FilterOutOpenConversationFromUnreadList(result, handle);
    }

    private WhatsAppSidebarScanResult FilterOutOpenConversationFromUnreadList(
        WhatsAppSidebarScanResult result,
        long handle)
    {
        var openChat = TryGetConversationTitleFromWindow(handle);
        if (string.IsNullOrWhiteSpace(openChat) || result.Chats.Count == 0)
            return result;

        var filtered = result.Chats
            .Where(c => !WhatsAppUnreadChatListParser.NamesMatch(c.ChatName, openChat))
            .ToList();

        if (filtered.Count == result.Chats.Count)
            return result;

        var unreadChatCount = filtered.Count > 0
            ? filtered.Count(c => c.UnreadCount > 0)
            : Math.Max(0, result.UnreadChatCount - 1);

        return new WhatsAppSidebarScanResult
        {
            Success = filtered.Count > 0 || unreadChatCount > 0,
            UnreadChatCount = Math.Max(unreadChatCount, filtered.Count(c => c.UnreadCount > 0)),
            Chats = filtered,
            Source = result.Source,
            RawOcrText = result.RawOcrText,
            FocusVerified = result.FocusVerified,
            DiagnosticImagePath = result.DiagnosticImagePath,
            FailureReason = filtered.Count == 0 && unreadChatCount > 0
                ? "Unread count detected — scroll WhatsApp chat list into view and Refresh again."
                : result.FailureReason
        };
    }

    private static string TryGetConversationTitleFromWindow(long handle)
    {
        if (handle <= 0)
            return string.Empty;

        var title = GetWindowTitle(handle);
        if (string.IsNullOrWhiteSpace(title))
            return string.Empty;

        var chat = WhatsAppUiAutomation.ExtractConversationTitle(title);
        return WhatsAppChatDetector.IsGenericWhatsAppTitle(chat) ? string.Empty : chat;
    }

    private static string GetWindowTitle(long windowHandle)
    {
        try
        {
            var handle = new IntPtr(windowHandle);
            var len = NativeMethods.GetWindowTextLength(handle);
            if (len <= 0)
                return string.Empty;

            var sb = new StringBuilder(len + 1);
            _ = NativeMethods.GetWindowText(handle, sb, sb.Capacity);
            return sb.ToString();
        }
        catch
        {
            return string.Empty;
        }
    }

    private WhatsAppSidebarScanResult BuildScanResultFromOcr(
        long handle,
        NativeMethods.RECT screenRect,
        int windowWidth,
        int windowHeight,
        OcrExtractionResult ocr,
        bool focused,
        string profileName,
        string? diagnosticImagePath,
        IReadOnlyList<WhatsAppGreenBadgeHit>? greenBadges = null,
        int navBadgeHint = 0,
        string? openChatName = null)
    {
        var merged = WhatsAppUnreadChatListParser.ParseFullWindow(
            ocr, windowWidth, windowHeight, greenBadges, navBadgeHint, openChatName);
        var rows = merged.Chats;
        var unreadChatCount = merged.UnreadChatCount;
        if (unreadChatCount == 0 && rows.Count > 0)
            unreadChatCount = rows.Count;

        var fullWindowRegion = new CaptureRegion { X = 0, Y = 0, Width = windowWidth, Height = windowHeight };
        var chats = rows.Select(c => ToSidebarChat(c, screenRect, fullWindowRegion)).ToList();
        var hasUnreadSignal = unreadChatCount > 0 || chats.Count > 0;

        return new WhatsAppSidebarScanResult
        {
            Success = hasUnreadSignal,
            UnreadChatCount = unreadChatCount,
            Chats = chats,
            Source = greenBadges is { Count: > 0 } && chats.Count > 0
                ? $"{profileName}+FullWindowParse+GreenBadge"
                : greenBadges is { Count: > 0 }
                    ? $"{profileName}+FullWindowParse+GreenBadge+Unnamed"
                    : $"{profileName}+FullWindowParse",
            FailureReason = hasUnreadSignal ? null : BuildDetailedFailure(new WhatsAppSidebarScanResult { RawOcrText = ocr.Text ?? string.Empty }, focused, diagnosticImagePath),
            RawOcrText = ocr.Text ?? string.Empty,
            FocusVerified = focused,
            DiagnosticImagePath = diagnosticImagePath
        };
    }

    private static List<WhatsAppGreenBadgeHit> ConfirmGreenChatBadges(
        IReadOnlyList<WhatsAppGreenBadgeHit> badges,
        OcrExtractionResult? ocr,
        int windowWidth,
        int windowHeight)
    {
        if (badges.Count == 0)
            return [];

        var confirmed = new List<WhatsAppGreenBadgeHit>();
        foreach (var badge in badges.OrderBy(b => b.CenterY))
        {
            var count = badge.UnreadCount;
            if (count <= 0 &&
                ocr is not null &&
                WhatsAppUnreadChatListParser.HasRecognizedContent(ocr))
            {
                count = WhatsAppUnreadChatListParser.FindRowBadgeNearY(
                    ocr.Lines, windowWidth, windowHeight, badge.CenterY);
            }

            if (count <= 0)
                count = 1;

            badge.UnreadCount = count;
            confirmed.Add(badge);
        }

        return confirmed;
    }

    private async Task EnrichGreenBadgeCountsAsync(
        byte[] fullBytes,
        List<WhatsAppGreenBadgeHit> greenBadges,
        CancellationToken cancellationToken)
    {
        foreach (var badge in greenBadges)
        {
            var patch = WhatsAppGreenBadgeDetector.CropBadgePatch(fullBytes, badge);
            if (patch.Length == 0)
                continue;

            var preprocessed = OcrImagePreprocessor.PreprocessColorBadgeCrop(patch);
            var ocr = await _ocr.ExtractTextAsync(preprocessed, cancellationToken).ConfigureAwait(false);
            var parsed = WhatsAppGreenBadgeDetector.ParseBadgeDigit(ocr.Text);
            if (parsed > 0)
                badge.UnreadCount = parsed;
            else if (badge.UnreadCount <= 0)
                badge.UnreadCount = 1;
        }
    }



    private static int ScoreScanResult(WhatsAppSidebarScanResult result)
    {
        var score = result.UnreadChatCount * 10 + result.Chats.Count * 40;
        if (result.Chats.Count >= 2)
            score += 30;
        if (result.Chats.Count >= 3)
            score += 40;
        if (result.UnreadChatCount > 0 && result.Chats.Count == result.UnreadChatCount)
            score += 60;
        if (result.Source.Contains("GreenBadge", StringComparison.OrdinalIgnoreCase))
            score += 120;
        else if (!result.Source.Contains("FullWindow", StringComparison.OrdinalIgnoreCase))
            score -= 80;
        if (result.Source.Contains("FullWindow", StringComparison.OrdinalIgnoreCase))
            score += 35;
        if (!string.IsNullOrWhiteSpace(result.RawOcrText))
            score += Math.Min(result.RawOcrText.Length / 40, 40);

        var timeLikeBadges = result.Chats.Count(c => c.UnreadCount is >= 10 and <= 23);
        score -= timeLikeBadges * 50;

        foreach (var chat in result.Chats)
        {
            if (chat.ChatName.Contains(':', StringComparison.Ordinal))
                score -= 60;
        }

        return score;
    }



    private IEnumerable<(string Name, CaptureRegion SidebarRegion, CaptureRegion NavRegion, CaptureRegion ChatListRegion)> BuildSidebarCaptureProfiles(

        int windowWidth,

        int windowHeight)

    {

        yield return (

            "DefaultSidebar",

            _layout.GetRegion(windowWidth, windowHeight, "Sidebar"),

            _layout.GetRegion(windowWidth, windowHeight, "NavStrip"),

            _layout.GetRegion(windowWidth, windowHeight, "ChatList"));



        yield return (

            "WideSidebar",

            CaptureRegion.FromRelative(windowWidth, windowHeight, 0.0, 0.0, 0.38, 1.0),

            CaptureRegion.FromRelative(windowWidth, windowHeight, 0.0, 0.04, 0.06, 0.20),

            CaptureRegion.FromRelative(windowWidth, windowHeight, 0.05, 0.05, 0.33, 0.94));



        yield return (

            "ChatListOnly",

            _layout.GetRegion(windowWidth, windowHeight, "ChatList"),

            _layout.GetRegion(windowWidth, windowHeight, "NavStrip"),

            CaptureRegion.FromRelative(windowWidth, windowHeight, 0.04, 0.05, 0.30, 0.94));

    }



    private WhatsAppSidebarScanResult BuildScanResult(

        long handle,

        NativeMethods.RECT screenRect,

        CaptureRegion sidebarRegion,

        CaptureRegion chatListRegion,

        CaptureRegion navRegion,

        OcrExtractionResult sidebarOcr,

        OcrExtractionResult navOcr,

        OcrExtractionResult listOcr,

        bool focused,

        string profileName = "DefaultSidebar",

        string? diagnosticImagePath = null)

    {

        var fullSummary = WhatsAppUnreadChatListParser.Parse(sidebarOcr, sidebarRegion.Width, sidebarRegion.Height);

        var navBadge = WhatsAppUnreadChatListParser.ParseNavBadge(navOcr, navRegion.Width, navRegion.Height);

        var listSummary = WhatsAppUnreadChatListParser.ParseChatList(listOcr, chatListRegion.Width, chatListRegion.Height);
        var merged = WhatsAppUnreadChatListParser.MergeSummaries(fullSummary, listSummary);

        var rows = merged.Chats;

        var unreadChatCount = navBadge > 0

            ? Math.Max(navBadge, Math.Max(merged.UnreadChatCount, merged.Chats.Count))

            : merged.UnreadChatCount;



        if (unreadChatCount == 0 && rows.Count > 0)

            unreadChatCount = rows.Count;



        var captureRegion = rows.Count > 0 && fullSummary.Chats.Count > 0 ? sidebarRegion : chatListRegion;

        var chats = rows.Select(c => ToSidebarChat(c, screenRect, captureRegion)).ToList();



        var rawText = string.Join("\n---\n", new[] { sidebarOcr.Text, navOcr.Text, listOcr.Text }

            .Where(t => !string.IsNullOrWhiteSpace(t))

            .Distinct());



        var hasOcr = WhatsAppUnreadChatListParser.HasRecognizedContent(sidebarOcr) ||

                     WhatsAppUnreadChatListParser.HasRecognizedContent(navOcr) ||

                     WhatsAppUnreadChatListParser.HasRecognizedContent(listOcr);



        var hasUnreadSignal = unreadChatCount > 0 || chats.Count > 0;



        _logger.LogInformation(

            "[SidebarScan] profile={Profile} handle={Handle} focused={Focused} navBadge={NavBadge} rows={Rows} total={Total} ocrLen={OcrLen}",

            profileName,

            handle,

            focused,

            navBadge,

            chats.Count,

            unreadChatCount,

            rawText.Length);



        return new WhatsAppSidebarScanResult

        {

            Success = hasUnreadSignal,

            UnreadChatCount = unreadChatCount,

            Chats = chats,

            Source = hasUnreadSignal

                ? $"{profileName}:{(navBadge > 0 && chats.Count > 0 ? "ScreenOCR-Nav+ChatList" : chats.Count > 0 ? "ScreenOCR-ChatList" : "ScreenOCR-NavStrip")}"

                : hasOcr ? "ScreenOCR-NoUnreadRows" : "ScreenOCR-Empty",

            FailureReason = hasUnreadSignal

                ? null

                : BuildDetailedFailure(new WhatsAppSidebarScanResult { RawOcrText = rawText }, focused, diagnosticImagePath),

            RawOcrText = rawText,

            FocusVerified = focused,

            DiagnosticImagePath = diagnosticImagePath

        };

    }



    private WhatsAppSidebarScanResult BuildNotificationFallback(long handle)
    {
        var estimate = _notificationMonitor.EstimateWhatsAppUnread();
        var titleUnread = CommunicationWindowParser.ExtractUnreadCount(GetWindowTitle(handle));
        var count = Math.Max(estimate, titleUnread);

        return new WhatsAppSidebarScanResult
        {
            Success = count > 0,
            UnreadChatCount = count,
            Chats = [],
            Source = count > 0
                ? titleUnread > estimate ? "TitleUnreadEstimate" : "NotificationEstimate"
                : "CacheMiss",
            FailureReason = count > 0
                ? null
                : "No cached scan — click Refresh now to read WhatsApp sidebar.",
            RawOcrText = string.Empty
        };
    }



    private async Task<OcrExtractionResult> CaptureAndOcrAsync(

        long windowHandle,

        CaptureRegion region,

        string profileName,

        CancellationToken cancellationToken)

    {

        var imageBytes = await WhatsAppSidebarCaptureHelper

            .CaptureRegionBestEffortAsync(_capture, windowHandle, region, cancellationToken)

            .ConfigureAwait(false);



        if (imageBytes.Length == 0 || !SidebarCaptureQuality.HasUsableCapture(imageBytes))

            return new OcrExtractionResult { Success = false, ErrorMessage = "Empty sidebar capture" };



        WhatsAppSidebarCaptureHelper.SaveDiagnosticCapture(imageBytes, windowHandle, profileName);

        return await RecognizeAsync(imageBytes, cancellationToken).ConfigureAwait(false);

    }



    private async Task<OcrExtractionResult> RecognizeAsync(byte[] imageBytes, CancellationToken cancellationToken)

    {

        var ocr = await _ocr.ExtractTextAsync(imageBytes, cancellationToken).ConfigureAwait(false);

        return WhatsAppUnreadChatListParser.NormalizeOcrResult(ocr);

    }



    private static WhatsAppSidebarChatInfo ToSidebarChat(

        WhatsAppParsedChatRow row,

        NativeMethods.RECT screenRect,

        CaptureRegion region) =>

        new()

        {

            ChatName = row.ChatName,

            UnreadCount = row.UnreadCount,

            ClickScreenX = screenRect.Left + region.X + row.ClickRegionX,

            ClickScreenY = screenRect.Top + region.Y + row.ClickRegionY

        };



    internal long ResolveHandleFromDiscovery(long? windowHandle)
    {
        if (windowHandle is > 0)
        {
            var title = GetWindowTitle(windowHandle.Value);
            var processName = TryGetProcessName(windowHandle.Value);
            if (WhatsAppWindowTitles.IsObservationTarget(processName, title))
            {
                var resolved = WhatsAppCaptureHandleResolver.Resolve(windowHandle.Value);
                if (WhatsAppCaptureHandleResolver.IsResolvableHandle(resolved))
                    return resolved;

                if (WhatsAppCaptureHandleResolver.IsResolvableHandle(windowHandle.Value))
                    return windowHandle.Value;
            }
        }

        var snapshot = _discoveryEngine.CurrentSnapshot;
        if (snapshot is not null)
        {
            foreach (var candidate in snapshot.Windows
                         .Where(w => WhatsAppWindowTitles.IsObservationTarget(w.ProcessName, w.Title))
                         .OrderByDescending(w => WhatsAppWindowTitles.ScoreObservationWindow(w.ProcessName, w.Title))
                         .ThenByDescending(w => w.IsActive))
            {
                var resolved = WhatsAppCaptureHandleResolver.Resolve(candidate.Handle);
                if (resolved <= 0)
                    resolved = candidate.Handle;

                if (WhatsAppCaptureHandleResolver.IsResolvableHandle(resolved))
                    return resolved;
            }
        }

        foreach (var (handle, _) in WhatsAppCaptureHandleResolver.RankWhatsAppHandles(windowHandle))
        {
            if (WhatsAppCaptureHandleResolver.IsResolvableHandle(handle))
                return handle;
        }

        var main = WhatsAppCaptureHandleResolver.GetMainWindowHandle();
        return WhatsAppCaptureHandleResolver.IsResolvableHandle(main) ? main : 0;
    }

    private static string? TryGetProcessName(long windowHandle)
    {
        try
        {
            NativeMethods.GetWindowThreadProcessId(new IntPtr(windowHandle), out var pid);
            if (pid == 0)
                return null;

            using var proc = Process.GetProcessById((int)pid);
            return proc.ProcessName;
        }
        catch
        {
            return null;
        }
    }



    private async Task<WhatsAppSidebarScanResult> TryChatListRegionFallbackAsync(
        long handle,
        NativeMethods.RECT screenRect,
        int windowWidth,
        int windowHeight,
        IReadOnlyList<WhatsAppChatListUiAutomation.UnreadChatRow> uiaRows,
        IReadOnlyList<WhatsAppChatListUiAutomation.UnreadChatRow> uiaMergeRows,
        string? openChat,
        int navBadgeHint,
        bool focused,
        IReadOnlyList<WhatsAppGreenBadgeHit> greenBadges,
        string? diagnosticImagePath,
        CancellationToken cancellationToken)
    {
        var chatListRegion = _layout.GetRegion(windowWidth, windowHeight, "ChatList");
        var chatListOcrRaw = await CaptureAndOcrAsync(handle, chatListRegion, "ChatListFallback", cancellationToken)
            .ConfigureAwait(false);
        var chatListOcr = WhatsAppUnreadChatListParser.ShiftOcrToWindowCoordinates(
            chatListOcrRaw,
            chatListRegion.X,
            chatListRegion.Y);

        if (!WhatsAppUnreadChatListParser.HasRecognizedContent(chatListOcr))
            return new WhatsAppSidebarScanResult { UnreadChatCount = navBadgeHint };

        var chatListSummary = WhatsAppUnreadChatListParser.ParseFullWindow(
            chatListOcr,
            windowWidth,
            windowHeight,
            greenBadges,
            navBadgeHint,
            openChat);

        if (chatListSummary.Chats.Count == 0)
        {
            var listOnly = WhatsAppUnreadChatListParser.ParseChatList(
                chatListOcrRaw,
                chatListRegion.Width,
                chatListRegion.Height);
            chatListSummary = new WhatsAppUnreadChatSummary
            {
                UnreadChatCount = Math.Max(navBadgeHint, listOnly.UnreadChatCount),
                TotalUnreadMessages = listOnly.TotalUnreadMessages,
                Chats = listOnly.Chats,
                Confidence = listOnly.Confidence
            };
        }

        return WhatsAppUnreadChatScanComposer.Compose(
            uiaRows,
            chatListSummary,
            greenBadges,
            screenRect,
            windowWidth,
            windowHeight,
            openChat,
            navBadgeHint,
            focused,
            "TieredScan+ChatListFallback",
            chatListOcr.Text ?? string.Empty,
            diagnosticImagePath,
            uiaMergeRows);
    }

    private static bool IsGoodResult(WhatsAppSidebarScanResult result) =>
        result.Chats.Count > 0;

    private static bool HasUnreadEstimate(WhatsAppSidebarScanResult result) =>
        result.UnreadChatCount > 0;



    private static bool TryGetCached(long handle, out WhatsAppSidebarScanResult result)

    {

        lock (CacheLock)

        {

            if (_cachedResult is not null &&

                _cachedHandle == handle &&

                DateTime.UtcNow - _cachedUtc <= CacheTtl)

            {

                result = _cachedResult;

                return true;

            }

        }



        result = new WhatsAppSidebarScanResult();

        return false;

    }



    private static bool TryGetLastGood(long handle, out WhatsAppSidebarScanResult result)

    {

        lock (CacheLock)

        {

            if (_lastGoodResult is not null &&

                _lastGoodHandle == handle &&

                DateTime.UtcNow - _lastGoodUtc <= LastGoodTtl &&

                IsGoodResult(_lastGoodResult))

            {

                result = _lastGoodResult;

                return true;

            }

        }



        result = new WhatsAppSidebarScanResult();

        return false;

    }



    public void InvalidateCache(long? handle = null)
    {
        lock (CacheLock)
        {
            if (handle is null or <= 0 ||
                _cachedHandle == handle ||
                _lastGoodHandle == handle)
            {
                _cachedResult = null;
                _cachedHandle = 0;
                _cachedUtc = DateTime.MinValue;
                _lastGoodResult = null;
                _lastGoodHandle = 0;
                _lastGoodUtc = DateTime.MinValue;
            }
        }
    }

    private static void StoreCache(long handle, WhatsAppSidebarScanResult result)

    {

        lock (CacheLock)

        {

            _cachedHandle = handle;

            _cachedUtc = DateTime.UtcNow;

            _cachedResult = result;



            if (IsGoodResult(result))

            {

                _lastGoodHandle = handle;

                _lastGoodUtc = DateTime.UtcNow;

                _lastGoodResult = result;

            }

        }

    }

}


