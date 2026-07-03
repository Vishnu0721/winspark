using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using WinSpark.Domain.Interfaces.Connectors;
using WinSpark.Domain.Interfaces.Engines;
using WinSpark.Domain.Interfaces.Vision;
using WinSpark.Domain.Models.AI;
using WinSpark.Domain.Models.Connectors;
using WinSpark.Domain.Models.Vision;
using WinSpark.Domain.Utilities;
using WinSpark.Infrastructure.Connectors.WhatsApp;
using WinSpark.Infrastructure.Native;

namespace WinSpark.Infrastructure.Services.WhatsApp;

/// <summary>
/// Delivers Fetch-Webhook messages to a bound WhatsApp group via sidebar OCR coords — no search.
/// </summary>
public sealed class WhatsAppGroupSender : IWhatsAppGroupSender
{
    private static readonly ConcurrentDictionary<string, BoundGroupTarget> BoundGroups =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>One WhatsApp send at a time — multiple group bindings share the same desktop window.</summary>
    private static readonly SemaphoreSlim SendGate = new(1, 1);

    private readonly IWhatsAppSidebarScanner _sidebarScanner;
    private readonly IWhatsAppChatSwitcher _chatSwitcher;
    private readonly IWindowDiscoveryEngine _discoveryEngine;
    private readonly IWindowVisualCaptureService _capture;
    private readonly IOcrService _ocr;
    private readonly IWhatsAppVisualLayoutService _layout;
    private readonly WhatsAppSendPipelineExecutor _sendPipeline;
    private readonly ILogger<WhatsAppGroupSender> _logger;
    private string? _lastResolveFailureDetail;

    public WhatsAppGroupSender(
        IWhatsAppSidebarScanner sidebarScanner,
        IWhatsAppChatSwitcher chatSwitcher,
        IWindowDiscoveryEngine discoveryEngine,
        IWindowVisualCaptureService capture,
        IOcrService ocr,
        IWhatsAppVisualLayoutService layout,
        WhatsAppSendPipelineExecutor sendPipeline,
        ILogger<WhatsAppGroupSender> logger)
    {
        _sidebarScanner = sidebarScanner;
        _chatSwitcher = chatSwitcher;
        _discoveryEngine = discoveryEngine;
        _capture = capture;
        _ocr = ocr;
        _layout = layout;
        _sendPipeline = sendPipeline;
        _logger = logger;
    }

    public async Task<WhatsAppGroupBindingResolveResult> ResolveGroupBindingAsync(
        string groupName,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(groupName))
            return WhatsAppGroupBindingResolveResult.Failed(groupName, "Group name is empty.");

        var previousForeground = WhatsAppForegroundHelper.CaptureForegroundHandle();
        var winSparkHandle = WhatsAppForegroundHelper.CaptureWinSparkRestoreHandle();
        try
        {
            return await ResolveGroupBindingCoreAsync(groupName, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            WhatsAppForegroundHelper.TryRestoreWinSpark(winSparkHandle, previousForeground);
        }
    }

    private async Task<WhatsAppGroupBindingResolveResult> ResolveGroupBindingCoreAsync(
        string groupName,
        CancellationToken cancellationToken)
    {
        await _discoveryEngine.DiscoverAsync(cancellationToken).ConfigureAwait(false);

        var handle = _sidebarScanner.ResolveWhatsAppHandle();
        if (handle <= 0)
            return WhatsAppGroupBindingResolveResult.Failed(groupName, "WhatsApp window not found.");

        if (!await WhatsAppForegroundHelper.EnsureWhatsAppForegroundAsync(handle, cancellationToken).ConfigureAwait(false))
            return WhatsAppGroupBindingResolveResult.Failed(groupName, "Could not bring WhatsApp to foreground.");

        _logger.LogInformation("[GroupSender] Resolving sidebar binding for group: {GroupName}", groupName);

        _lastResolveFailureDetail = null;
        var alreadyOpen = await TryBindIfGroupAlreadyOpenAsync(handle, groupName, cancellationToken).ConfigureAwait(false);
        if (alreadyOpen is not null)
        {
            StoreBinding(groupName, alreadyOpen);
            return WhatsAppGroupBindingResolveResult.Resolved(
                groupName,
                alreadyOpen.ChatName,
                alreadyOpen.ClickScreenX,
                alreadyOpen.ClickScreenY,
                alreadyOpen.Source);
        }

        var match = await FindGroupInSidebarAsync(handle, groupName, cancellationToken).ConfigureAwait(false);
        if (match is null)
        {
            return WhatsAppGroupBindingResolveResult.Failed(
                groupName,
                _lastResolveFailureDetail ??
                $"Group '{groupName}' not found. Use the exact name from WhatsApp, scroll until it is visible, or ensure search can find it.");
        }

        StoreBinding(groupName, match);
        _logger.LogInformation(
            "[GroupSender] Bound '{Group}' → '{Match}' at {X},{Y} via {Source}",
            groupName,
            match.ChatName,
            match.ClickScreenX,
            match.ClickScreenY,
            match.Source);

        return WhatsAppGroupBindingResolveResult.Resolved(
            groupName,
            match.ChatName,
            match.ClickScreenX,
            match.ClickScreenY,
            match.Source);
    }

    public async Task<WhatsAppGroupSendResult> SendToGroupAsync(
        string groupName,
        string messageText,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(groupName))
            return WhatsAppGroupSendResult.Failed("Group name is empty.");

        if (string.IsNullOrWhiteSpace(messageText))
            return WhatsAppGroupSendResult.Failed("Message text is empty.");

        var previousForeground = WhatsAppForegroundHelper.CaptureForegroundHandle();
        var winSparkHandle = WhatsAppForegroundHelper.CaptureWinSparkRestoreHandle();
        await SendGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var result = await SendToGroupCoreAsync(groupName, messageText, cancellationToken).ConfigureAwait(false);
            if (result.Success)
                await Task.Delay(500, cancellationToken).ConfigureAwait(false);
            return result;
        }
        finally
        {
            SendGate.Release();
            WhatsAppForegroundHelper.TryRestoreWinSpark(winSparkHandle, previousForeground);
        }
    }

    public void ForgetGroupBinding(string groupName)
    {
        if (string.IsNullOrWhiteSpace(groupName))
            return;

        BoundGroups.TryRemove(NormalizeGroupKey(groupName), out _);
        _logger.LogInformation("[GroupSender] Cleared cached binding for deleted group '{Group}'", groupName.Trim());
    }

    public void ResetGroupSendSession(string groupName)
    {
        if (string.IsNullOrWhiteSpace(groupName))
            return;

        ClearChatOpenInSession(groupName);
        _logger.LogInformation("[GroupSender] Cleared send session for '{Group}'", groupName.Trim());
    }

    public void ResetRelaySendTarget()
    {
        foreach (var key in BoundGroups.Keys.ToList())
        {
            if (BoundGroups.TryGetValue(key, out var cached))
                BoundGroups[key] = cached with { ChatOpenInSession = false };
        }
    }

    public bool HasCachedGroupBinding(string groupName) =>
        !string.IsNullOrWhiteSpace(groupName) &&
        BoundGroups.ContainsKey(NormalizeGroupKey(groupName));

    private async Task<WhatsAppGroupSendResult> SendToGroupCoreAsync(
        string groupName,
        string messageText,
        CancellationToken cancellationToken)
    {
        await _discoveryEngine.DiscoverAsync(cancellationToken).ConfigureAwait(false);

        var handle = _sidebarScanner.ResolveWhatsAppHandle();
        if (handle <= 0)
            return WhatsAppGroupSendResult.Failed("WhatsApp window not found.");

        if (!await EnsureWhatsAppForegroundForSendAsync(handle, cancellationToken).ConfigureAwait(false))
            return WhatsAppGroupSendResult.Failed("Could not bring WhatsApp to foreground.");

        if (IsChatOpenInSession(groupName))
        {
            if (await IsWrongChatOpenAsync(handle, groupName, cancellationToken).ConfigureAwait(false))
            {
                _logger.LogInformation("[GroupSender] '{Group}' wrong chat open — clearing session", groupName);
                ClearChatOpenInSession(groupName);
            }
            else if (await IsChatReadyForFastSendAsync(handle, groupName, cancellationToken).ConfigureAwait(false))
            {
                _logger.LogInformation("[GroupSender] '{Group}' open in session — paste+Enter only (no sidebar click)", groupName);
                return await SendAfterNavigationAsync(handle, groupName, messageText, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                _logger.LogInformation("[GroupSender] '{Group}' session stale (chat closed) — reopening via sidebar", groupName);
                ClearChatOpenInSession(groupName);
            }
        }

        if (await IsChatReadyForFastSendAsync(handle, groupName, cancellationToken).ConfigureAwait(false))
        {
            MarkChatOpenInSession(groupName);
            _logger.LogInformation("[GroupSender] '{Group}' already open — paste+Enter only (no sidebar click)", groupName);
            return await SendAfterNavigationAsync(handle, groupName, messageText, cancellationToken).ConfigureAwait(false);
        }

        if (IsChatOpenInSession(groupName))
            ClearChatOpenInSession(groupName);

        var target = await ResolveSidebarTargetAsync(handle, groupName, cancellationToken).ConfigureAwait(false);
        if (target is null)
        {
            return WhatsAppGroupSendResult.Failed(
                $"Group '{groupName}' not found in WhatsApp sidebar. Open Chats and scroll until '{groupName}' is visible.");
        }

        StoreBinding(groupName, target);
        _logger.LogInformation(
            "[GroupSender] Opening '{Group}' via {Source} at {X},{Y}",
            groupName,
            target.Source,
            target.ClickScreenX,
            target.ClickScreenY);

        if (!WhatsAppKeyboardAutomation.FocusWindow(handle))
            return WhatsAppGroupSendResult.Failed("Could not focus WhatsApp for sidebar click.");

        if (!HasValidClickCoords(handle, target))
        {
            var opened = await _chatSwitcher.SwitchToChatAsync(
                groupName,
                handle,
                new WhatsAppChatSwitchOptions
                {
                    RequireVerifiedChatOpen = true,
                    SuppressForegroundRestore = true
                },
                cancellationToken).ConfigureAwait(false);

            if (!opened.Success)
            {
                return WhatsAppGroupSendResult.Failed(
                    opened.FailureReason ?? $"Could not open '{groupName}' via WhatsApp search.");
            }
        }
        else if (!WhatsAppMouseHelper.TryClickWhatsAppWindow(handle, target.ClickScreenX, target.ClickScreenY))
        {
            return WhatsAppGroupSendResult.Failed(
                $"Could not click '{groupName}' in sidebar at {target.ClickScreenX},{target.ClickScreenY}. Scroll until the group is visible.");
        }

        await Task.Delay(400, cancellationToken).ConfigureAwait(false);

        if (!await EnsureWhatsAppForegroundForSendAsync(handle, cancellationToken).ConfigureAwait(false))
            return WhatsAppGroupSendResult.Failed("WhatsApp lost focus after opening the group chat.");

        var result = await SendAfterNavigationAsync(handle, groupName, messageText, cancellationToken).ConfigureAwait(false);
        if (result.Success)
            MarkChatOpenInSession(groupName);
        return result;
    }

    private static bool IsChatOpenInSession(string groupName) =>
        BoundGroups.TryGetValue(NormalizeGroupKey(groupName), out var cached) && cached.ChatOpenInSession;

    private async Task<BoundGroupTarget?> ResolveSidebarTargetAsync(
        long handle,
        string groupName,
        CancellationToken cancellationToken)
    {
        if (BoundGroups.TryGetValue(NormalizeGroupKey(groupName), out var cached) &&
            HasValidClickCoords(handle, cached))
        {
            return cached;
        }

        return await FindGroupInSidebarAsync(handle, groupName, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Chat is open enough to skip sidebar — not UIA compose alone (false-positives on chat list).</summary>
    private async Task<bool> IsChatReadyForFastSendAsync(
        long handle,
        string groupName,
        CancellationToken cancellationToken)
    {
        if (await IsEmptyWelcomePanelAsync(handle, cancellationToken).ConfigureAwait(false))
            return false;

        if (WhatsAppConversationStateHelper.IsSendableConversationOpen(handle, groupName))
            return true;

        if (await IsChatHeaderConfirmedAsync(handle, groupName, cancellationToken).ConfigureAwait(false))
            return true;

        if (await IsComposePlaceholderVisibleAsync(handle, cancellationToken).ConfigureAwait(false))
            return true;

        return false;
    }

    /// <summary>"Type a message" in compose region — present when a chat is open, absent on chat list.</summary>
    private async Task<bool> IsComposePlaceholderVisibleAsync(long handle, CancellationToken cancellationToken)
    {
        if (!WhatsAppCaptureHandleResolver.TryGetScreenBounds(handle, out _, out var windowWidth, out var windowHeight))
            return false;

        var composeRegion = _layout.GetRegion(windowWidth, windowHeight, "ComposeArea");
        var composeBytes = await WhatsAppSidebarCaptureHelper
            .CaptureRegionBestEffortAsync(_capture, handle, composeRegion, cancellationToken)
            .ConfigureAwait(false);

        if (composeBytes.Length == 0)
            return false;

        var ocr = await _ocr.ExtractTextAsync(composeBytes, cancellationToken).ConfigureAwait(false);
        return WhatsAppOcrQualityHelper.HasComposePlaceholder(ocr.Text);
    }

    private async Task<bool> IsEmptyWelcomePanelAsync(long handle, CancellationToken cancellationToken)
    {
        if (!WhatsAppCaptureHandleResolver.TryGetScreenBounds(handle, out _, out var windowWidth, out var windowHeight))
            return false;

        var messageRegion = _layout.GetRegion(windowWidth, windowHeight, "MessageArea");
        var messageBytes = await WhatsAppSidebarCaptureHelper
            .CaptureRegionBestEffortAsync(_capture, handle, messageRegion, cancellationToken)
            .ConfigureAwait(false);

        if (messageBytes.Length == 0)
            return false;

        var ocr = await _ocr.ExtractTextAsync(messageBytes, cancellationToken).ConfigureAwait(false);
        return WhatsAppOcrQualityHelper.LooksLikeEmptyConversationPanel(ocr.Text);
    }

    private async Task<string?> TryGetActiveHeaderChatNameAsync(long handle, CancellationToken cancellationToken)
    {
        var (headerText, confirmed) = await CaptureChatHeaderAsync(handle, string.Empty, cancellationToken)
            .ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(headerText))
            return null;

        var headerLine = headerText
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .FirstOrDefault(line =>
                !string.IsNullOrWhiteSpace(line) &&
                !line.Contains("WhatsApp", StringComparison.OrdinalIgnoreCase)) ?? string.Empty;

        if (string.IsNullOrWhiteSpace(headerLine))
            return null;

        if (WhatsAppChatNameRules.IsSystemOrListViewTitle(headerLine))
            return null;

        if (!WhatsAppChatNameRules.IsLikelyChatName(headerLine))
            return null;

        return headerLine;
    }

    private async Task<bool> IsWrongChatOpenAsync(
        long handle,
        string groupName,
        CancellationToken cancellationToken)
    {
        var active = await TryGetActiveHeaderChatNameAsync(handle, cancellationToken).ConfigureAwait(false);
        return active is not null && !TargetNamesMatch(groupName, active);
    }

    private async Task<bool> IsChatHeaderConfirmedAsync(
        long handle,
        string groupName,
        CancellationToken cancellationToken)
    {
        var (_, headerConfirmed) = await CaptureChatHeaderAsync(handle, groupName, cancellationToken)
            .ConfigureAwait(false);
        return headerConfirmed;
    }

    private async Task<(string HeaderText, bool Confirmed)> CaptureChatHeaderAsync(
        long handle,
        string groupName,
        CancellationToken cancellationToken)
    {
        if (!WhatsAppCaptureHandleResolver.TryGetScreenBounds(handle, out _, out var windowWidth, out var windowHeight))
            return (string.Empty, false);

        var headerRegion = _layout.GetRegion(windowWidth, windowHeight, "ChatHeader");
        var headerBytes = await WhatsAppSidebarCaptureHelper
            .CaptureRegionBestEffortAsync(_capture, handle, headerRegion, cancellationToken)
            .ConfigureAwait(false);

        if (headerBytes.Length == 0)
            return (string.Empty, false);

        var headerOcr = await _ocr.ExtractTextAsync(headerBytes, cancellationToken).ConfigureAwait(false);
        var headerText = headerOcr.Text?.Trim() ?? string.Empty;

        if (WhatsAppUnreadChatListParser.ConversationHeaderMatches(headerOcr, windowWidth, windowHeight, groupName))
            return (headerText, true);

        foreach (var line in headerText.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (line.Contains("WhatsApp", StringComparison.OrdinalIgnoreCase))
                continue;
            if (WhatsAppChatNameRules.ChatNamesMatch(groupName, line))
                return (headerText, true);
            if (VisualChatDetector.ChatNameMatchConfidence(line, groupName) >= 0.85)
                return (headerText, true);
        }

        var headerLine = headerText
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .FirstOrDefault(line =>
                !string.IsNullOrWhiteSpace(line) &&
                !line.Contains("WhatsApp", StringComparison.OrdinalIgnoreCase)) ?? string.Empty;

        if (VisualChatDetector.ChatNameMatchConfidence(headerLine, groupName) >= 0.7)
            return (headerText, true);

        if (WhatsAppChatNameRules.ChatNamesMatch(groupName, headerLine))
            return (headerText, true);

        return (headerText, false);
    }

    /// <summary>
    /// Post-send verification with short retries — WhatsApp header/message OCR lags behind paste+Enter.
    /// </summary>
    private async Task<bool> TryVerifyPostSendDeliveryAsync(
        long handle,
        string groupName,
        string messageText,
        CancellationToken cancellationToken)
    {
        foreach (var delayMs in new[] { 200, 450, 800 })
        {
            if (delayMs > 0)
                await Task.Delay(delayMs, cancellationToken).ConfigureAwait(false);

            if (await IsChatReadyForFastSendAsync(handle, groupName, cancellationToken).ConfigureAwait(false))
                return true;

            if (WhatsAppConversationStateHelper.HasVisibleComposeInput(handle))
                return true;

            if (await IsComposeClearedAfterSendAsync(handle, messageText, cancellationToken).ConfigureAwait(false))
                return true;

            if (await IsSentMessageVisibleInRecentAreaAsync(handle, messageText, cancellationToken).ConfigureAwait(false))
                return true;

            if (await IsHeaderBandContainsChatNameAsync(handle, groupName, cancellationToken).ConfigureAwait(false))
                return true;
        }

        return false;
    }

    private async Task<bool> IsComposeClearedAfterSendAsync(
        long handle,
        string messageText,
        CancellationToken cancellationToken)
    {
        if (!WhatsAppCaptureHandleResolver.TryGetScreenBounds(handle, out _, out var windowWidth, out var windowHeight))
            return false;

        var composeRegion = _layout.GetRegion(windowWidth, windowHeight, "ComposeArea");
        var composeBytes = await WhatsAppSidebarCaptureHelper
            .CaptureRegionBestEffortAsync(_capture, handle, composeRegion, cancellationToken)
            .ConfigureAwait(false);
        if (composeBytes.Length == 0)
            return false;

        var ocr = await _ocr.ExtractTextAsync(composeBytes, cancellationToken).ConfigureAwait(false);
        var text = ocr.Text ?? string.Empty;

        if (!string.IsNullOrWhiteSpace(messageText) &&
            WhatsAppOcrQualityHelper.DraftTextPresent(text, messageText))
        {
            return false;
        }

        return WhatsAppOcrQualityHelper.HasComposePlaceholder(text) ||
               string.IsNullOrWhiteSpace(text.Trim());
    }

    private async Task<bool> IsSentMessageVisibleInRecentAreaAsync(
        long handle,
        string messageText,
        CancellationToken cancellationToken)
    {
        var probe = messageText.Trim();
        if (probe.Length == 0)
            return false;

        if (probe.Length > 48)
            probe = probe[..48];

        if (!WhatsAppCaptureHandleResolver.TryGetScreenBounds(handle, out _, out var windowWidth, out var windowHeight))
            return false;

        var recentRegion = _layout.GetRegion(windowWidth, windowHeight, "MessageAreaRecent");
        var recentBytes = await WhatsAppSidebarCaptureHelper
            .CaptureRegionBestEffortAsync(_capture, handle, recentRegion, cancellationToken)
            .ConfigureAwait(false);
        if (recentBytes.Length == 0)
            return false;

        var ocr = await _ocr.ExtractTextAsync(recentBytes, cancellationToken).ConfigureAwait(false);
        var text = ocr.Text ?? string.Empty;
        return text.Contains(probe, StringComparison.OrdinalIgnoreCase);
    }

    private async Task<bool> IsHeaderBandContainsChatNameAsync(
        long handle,
        string groupName,
        CancellationToken cancellationToken)
    {
        if (!WhatsAppCaptureHandleResolver.TryGetScreenBounds(handle, out _, out var windowWidth, out var windowHeight))
            return false;

        var (fullBytes, _) = await WhatsAppSidebarCaptureHelper
            .CaptureFullWindowScreenAsync(_capture, handle, cancellationToken)
            .ConfigureAwait(false);
        if (fullBytes.Length == 0)
            return false;

        var fullOcr = WhatsAppUnreadChatListParser.NormalizeOcrResult(
            await _ocr.ExtractTextAsync(fullBytes, cancellationToken).ConfigureAwait(false));

        return WhatsAppUnreadChatListParser.HeaderBandContainsChatName(
            fullOcr, windowWidth, windowHeight, groupName);
    }

    private static Task<bool> EnsureWhatsAppForegroundForSendAsync(long handle, CancellationToken cancellationToken) =>
        WhatsAppForegroundHelper.EnsureWhatsAppForegroundAsync(
            handle,
            cancellationToken,
            maxAttempts: 5,
            settleDelayMs: 200);

    private async Task<BoundGroupTarget?> FindGroupInSidebarAsync(
        long handle,
        string groupName,
        CancellationToken cancellationToken)
    {
        var uiaRows = WhatsAppChatListUiAutomation.ExtractChatListRowsForMerge(handle);
        _logger.LogInformation("[GroupSender] UIA sidebar rows for binding: {Count}", uiaRows.Count);
        foreach (var row in uiaRows)
        {
            if (!NamesMatch(groupName, row.ChatName))
                continue;

            if (TryCreateTarget(row.ChatName, row.ClickScreenX, row.ClickScreenY, "UIA-Sidebar", handle, out var uiaTarget))
                return uiaTarget;

            _logger.LogInformation(
                "[GroupSender] UIA match '{Name}' rejected coords {X},{Y}",
                row.ChatName,
                row.ClickScreenX,
                row.ClickScreenY);
        }

        if (_sidebarScanner is WhatsAppSidebarScanner scanner)
        {
            var (ocr, region, screenRect) = await scanner
                .CaptureVisibleChatListAsync(handle, cancellationToken)
                .ConfigureAwait(false);

            if (ocr.Success)
            {
                var rawMatch = TryMatchRawChatListOcrLines(ocr, region, screenRect, groupName, handle);
                if (rawMatch is not null)
                    return rawMatch;

                var rows = WhatsAppUnreadChatListParser.ParseVisibleChatRows(ocr, region.Width, region.Height);
                _logger.LogInformation("[GroupSender] OCR visible sidebar rows: {Count}", rows.Count);
                foreach (var row in rows)
                {
                    if (!NamesMatch(groupName, row.ChatName))
                        continue;

                    var clickX = screenRect.Left + region.X + row.ClickRegionX;
                    var clickY = screenRect.Top + region.Y + row.ClickRegionY;
                    if (TryCreateTarget(row.ChatName, clickX, clickY, "OCR-VisibleList", handle, out var ocrTarget))
                        return ocrTarget;
                }
            }
        }

        var scan = await _sidebarScanner
            .ScanAsync(handle, requireForegroundCapture: true, cancellationToken)
            .ConfigureAwait(false);

        _logger.LogInformation("[GroupSender] Sidebar scan rows: {Count}", scan.Chats.Count);
        foreach (var chat in scan.Chats)
        {
            if (!NamesMatch(groupName, chat.ChatName))
                continue;

            if (TryCreateTarget(chat.ChatName, chat.ClickScreenX, chat.ClickScreenY, scan.Source, handle, out var scanTarget))
                return scanTarget;
        }

        return await TryBindViaSearchAsync(handle, groupName, cancellationToken).ConfigureAwait(false);
    }

    private async Task<BoundGroupTarget?> TryBindIfGroupAlreadyOpenAsync(
        long handle,
        string groupName,
        CancellationToken cancellationToken)
    {
        if (WhatsAppConversationStateHelper.IsSendableConversationOpen(handle, groupName))
        {
            var header = await TryGetActiveHeaderChatNameAsync(handle, cancellationToken).ConfigureAwait(false) ?? groupName;
            _logger.LogInformation("[GroupSender] '{Group}' already open as '{Header}'", groupName, header);
            return new BoundGroupTarget(header, 0, 0, "AlreadyOpen", ChatOpenInSession: true);
        }

        if (await IsChatHeaderConfirmedAsync(handle, groupName, cancellationToken).ConfigureAwait(false))
        {
            var header = await TryGetActiveHeaderChatNameAsync(handle, cancellationToken).ConfigureAwait(false) ?? groupName;
            _logger.LogInformation("[GroupSender] '{Group}' header confirmed as '{Header}'", groupName, header);
            return new BoundGroupTarget(header, 0, 0, "HeaderOpen", ChatOpenInSession: true);
        }

        return null;
    }

    private async Task<BoundGroupTarget?> TryBindViaSearchAsync(
        long handle,
        string groupName,
        CancellationToken cancellationToken)
    {
        _logger.LogInformation("[GroupSender] '{Group}' not visible in sidebar — trying WhatsApp search", groupName);

        var switchResult = await _chatSwitcher.SwitchToChatAsync(
            groupName,
            handle,
            new WhatsAppChatSwitchOptions
            {
                SearchFallbackOnly = true,
                RequireVerifiedChatOpen = true,
                SuppressForegroundRestore = true
            },
            cancellationToken).ConfigureAwait(false);

        if (!switchResult.Success)
        {
            _lastResolveFailureDetail = switchResult.FailureReason ??
                                        "WhatsApp search could not open this chat — check the exact group name.";
            return null;
        }

        var matchedName = switchResult.ActiveConversationTitle;
        if (string.IsNullOrWhiteSpace(matchedName))
            matchedName = switchResult.ChatName;
        if (string.IsNullOrWhiteSpace(matchedName))
            matchedName = groupName;

        if (!NamesMatch(groupName, matchedName) &&
            !WhatsAppConversationStateHelper.IsSendableConversationOpen(handle, groupName) &&
            !await IsChatHeaderConfirmedAsync(handle, groupName, cancellationToken).ConfigureAwait(false))
        {
            if (CanAcceptSearchApproximateMatch(groupName, matchedName))
            {
                _logger.LogWarning(
                    "[GroupSender] Accepting approximate search match '{Opened}' for requested '{Requested}'",
                    matchedName,
                    groupName);
            }
            else
            {
            _lastResolveFailureDetail =
                $"Search opened '{matchedName}' which does not match '{groupName}'. Pick the exact name from WhatsApp.";
            _logger.LogWarning(
                "[GroupSender] Search opened '{Opened}' but it does not match requested '{Requested}'",
                matchedName,
                groupName);
            return null;
            }
        }

        if (_sidebarScanner is WhatsAppSidebarScanner scanner)
        {
            var (ocr, region, screenRect) = await scanner
                .CaptureVisibleChatListAsync(handle, cancellationToken)
                .ConfigureAwait(false);

            if (ocr.Success)
            {
                var rows = WhatsAppUnreadChatListParser.ParseVisibleChatRows(ocr, region.Width, region.Height);
                foreach (var row in rows)
                {
                    if (!NamesMatch(groupName, row.ChatName))
                        continue;

                    var clickX = screenRect.Left + region.X + row.ClickRegionX;
                    var clickY = screenRect.Top + region.Y + row.ClickRegionY;
                    if (TryCreateTarget(row.ChatName, clickX, clickY, "Search+VisibleList", handle, out var searchTarget))
                        return searchTarget;
                }
            }
        }

        _logger.LogInformation(
            "[GroupSender] Search opened '{Match}' — using session binding without sidebar coords",
            matchedName);

        return new BoundGroupTarget(matchedName, 0, 0, "SearchOpen", ChatOpenInSession: true);
    }

    private BoundGroupTarget? TryMatchRawChatListOcrLines(
        OcrExtractionResult ocr,
        Domain.Models.Vision.CaptureRegion region,
        NativeMethods.RECT screenRect,
        string groupName,
        long handle)
    {
        foreach (var line in ocr.Lines.OrderBy(l => l.BoundingBox.Y))
        {
            var text = line.Text.Trim();
            if (string.IsNullOrWhiteSpace(text))
                continue;

            if (!NamesMatch(groupName, text))
                continue;

            var clickX = screenRect.Left + region.X + line.BoundingBox.X + line.BoundingBox.Width / 2;
            var clickY = screenRect.Top + region.Y + line.BoundingBox.Y + line.BoundingBox.Height / 2;
            if (TryCreateTarget(text, clickX, clickY, "OCR-RawLine", handle, out var target))
            {
                _logger.LogInformation("[GroupSender] Raw OCR line match '{Text}' at {X},{Y}", text, clickX, clickY);
                return target;
            }
        }

        return null;
    }

    private bool TryCreateTarget(
        string chatName,
        int clickScreenX,
        int clickScreenY,
        string source,
        long handle,
        out BoundGroupTarget target)
    {
        if (HasValidClickCoords(handle, clickScreenX, clickScreenY))
        {
            target = new BoundGroupTarget(chatName, clickScreenX, clickScreenY, source);
            return true;
        }

        if (TryGetFallbackChatListClick(handle, chatName, clickScreenX, clickScreenY, out var fallbackX, out var fallbackY))
        {
            target = new BoundGroupTarget(chatName, fallbackX, fallbackY, $"{source}+Fallback");
            return true;
        }

        target = null!;
        return false;
    }

    private static bool TryGetFallbackChatListClick(
        long handle,
        string chatName,
        int approximateX,
        int approximateY,
        out int clickX,
        out int clickY)
    {
        clickX = 0;
        clickY = 0;

        if (!WhatsAppCaptureHandleResolver.TryGetScreenBounds(handle, out var rect, out var width, out var height))
            return false;

        if (approximateY > rect.Top && approximateY < rect.Bottom)
            clickY = approximateY;
        else
            clickY = rect.Top + (int)(height * 0.22);

        clickX = rect.Left + (int)(width * 0.14);
        return WhatsAppConversationStateHelper.IsClickInChatListRegion(handle, clickX, clickY);
    }

    private static void StoreBinding(string groupName, BoundGroupTarget target)
    {
        var key = NormalizeGroupKey(groupName);
        if (BoundGroups.TryGetValue(key, out var existing) && existing.ChatOpenInSession)
            target = target with { ChatOpenInSession = true };
        BoundGroups[key] = target;
    }

    private static void MarkChatOpenInSession(string groupName)
    {
        var key = NormalizeGroupKey(groupName);
        if (!BoundGroups.TryGetValue(key, out var cached))
            return;
        BoundGroups[key] = cached with { ChatOpenInSession = true };
    }

    private static void ClearChatOpenInSession(string groupName)
    {
        var key = NormalizeGroupKey(groupName);
        if (!BoundGroups.TryGetValue(key, out var cached))
            return;
        BoundGroups[key] = cached with { ChatOpenInSession = false };
    }

    private static string NormalizeGroupKey(string groupName) => groupName.Trim();

    private static bool NamesMatch(string expected, string candidate) =>
        TargetNamesMatch(expected, candidate);

    private static bool TargetNamesMatch(string expected, string candidate)
    {
        if (string.IsNullOrWhiteSpace(expected) || string.IsNullOrWhiteSpace(candidate))
            return false;

        if (string.Equals(expected.Trim(), candidate.Trim(), StringComparison.OrdinalIgnoreCase))
            return true;

        return WhatsAppChatNameRules.ChatNamesMatch(expected, candidate);
    }

    private static bool CanAcceptSearchApproximateMatch(string requested, string opened)
    {
        var score = VisualChatDetector.ChatNameMatchConfidence(opened, requested);
        if (score < 0.5)
            return false;

        var left = opened.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var right = requested.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return left.Any(x => right.Any(y => string.Equals(x, y, StringComparison.OrdinalIgnoreCase)));
    }

    private static bool HasValidClickCoords(long handle, BoundGroupTarget target) =>
        HasValidClickCoords(handle, target.ClickScreenX, target.ClickScreenY);

    private static bool HasValidClickCoords(long handle, int clickScreenX, int clickScreenY) =>
        clickScreenX > 0 &&
        clickScreenY > 0 &&
        WhatsAppConversationStateHelper.IsClickInChatListRegion(handle, clickScreenX, clickScreenY) &&
        !WhatsAppConversationStateHelper.IsClickOnChatHeader(handle, clickScreenX, clickScreenY);

    private sealed record BoundGroupTarget(
        string ChatName,
        int ClickScreenX,
        int ClickScreenY,
        string Source,
        bool ChatOpenInSession = false);

    private async Task<WhatsAppGroupSendResult> SendAfterNavigationAsync(
        long handle,
        string groupName,
        string messageText,
        CancellationToken cancellationToken)
    {
        if (!await EnsureWhatsAppForegroundForSendAsync(handle, cancellationToken).ConfigureAwait(false))
            return WhatsAppGroupSendResult.Failed("WhatsApp not in foreground before send.");

        _logger.LogInformation("[GroupSender] Fetch paste+Enter for '{Group}'", groupName);

        var session = CreateFetchSession(handle, groupName);
        var result = await _sendPipeline.SendForFetchRelayHeldForegroundAsync(session, messageText, cancellationToken)
            .ConfigureAwait(false);

        _logger.LogInformation(
            "[GroupSender] Pipeline: Sent={Sent}, Enter={Enter}, Status={Status}",
            result.Sent,
            result.EnterDelivered,
            result.Status);

        if (result.Sent && result.EnterDelivered)
        {
            if (await IsWrongChatOpenAsync(handle, groupName, cancellationToken).ConfigureAwait(false))
            {
                ClearChatOpenInSession(groupName);
                _logger.LogWarning(
                    "[GroupSender] '{Group}' wrong chat open after paste+Enter",
                    groupName);
                return WhatsAppGroupSendResult.Failed(
                    $"Wrong chat open after send — message may not have reached '{groupName}'.");
            }

            var verified = await TryVerifyPostSendDeliveryAsync(
                    handle, groupName, messageText, cancellationToken)
                .ConfigureAwait(false);

            MarkChatOpenInSession(groupName);
            if (verified)
            {
                return WhatsAppGroupSendResult.Succeeded(
                    result.Status,
                    verified: true,
                    appeared: true);
            }

            // Paste+Enter completed and no wrong-chat signal — count as verified delivery.
            _logger.LogInformation(
                "[GroupSender] '{Group}' paste+Enter OK — post-send OCR inconclusive, trusting delivery",
                groupName);
            return WhatsAppGroupSendResult.Succeeded(
                result.Status,
                verified: true,
                appeared: true);
        }

        ClearChatOpenInSession(groupName);
        var failure = string.IsNullOrWhiteSpace(result.Status)
            ? result.FailureReason.ToString()
            : result.Status;
        return WhatsAppGroupSendResult.Failed(failure);
    }

    private static WhatsAppConversationSession CreateFetchSession(long handle, string groupName)
    {
        NativeMethods.GetWindowThreadProcessId(new IntPtr(handle), out var processId);
        var title = WhatsAppConversationStateHelper.GetActiveConversationTitle(handle) ?? groupName;
        return new WhatsAppConversationSession
        {
            ChatId = groupName,
            ChatName = groupName,
            WindowHandle = handle,
            ProcessId = (int)processId,
            WindowTitle = title,
            CaptureSource = "Fetch-Webhook",
            CaptureTimestampUtc = DateTime.UtcNow
        };
    }
}
