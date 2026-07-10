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
    private readonly WhatsAppChatNavigationService _chatNavigation;
    private readonly WhatsAppReliableChatAutomation _reliable;
    private readonly ILogger<WhatsAppGroupSender> _logger;
    private string? _lastReopenFailureDetail;

    /// <summary>
    /// THE single "is the target chat open?" decision. Verify, send, session fast-path and
    /// the pre/post-paste guards all route through this so every layer agrees. See
    /// <see cref="WhatsAppConversationGate"/> for the one rule.
    /// </summary>
    private Task<WhatsAppConversationGateResult> EvaluateGateAsync(
        long handle,
        string groupName,
        CancellationToken cancellationToken) =>
        WhatsAppConversationGate.EvaluateAsync(handle, groupName, _capture, _ocr, _layout, cancellationToken);

    public WhatsAppGroupSender(
        IWhatsAppSidebarScanner sidebarScanner,
        IWhatsAppChatSwitcher chatSwitcher,
        IWindowDiscoveryEngine discoveryEngine,
        IWindowVisualCaptureService capture,
        IOcrService ocr,
        IWhatsAppVisualLayoutService layout,
        WhatsAppSendPipelineExecutor sendPipeline,
        WhatsAppChatNavigationService chatNavigation,
        WhatsAppReliableChatAutomation reliable,
        ILogger<WhatsAppGroupSender> logger)
    {
        _sidebarScanner = sidebarScanner;
        _chatSwitcher = chatSwitcher;
        _discoveryEngine = discoveryEngine;
        _capture = capture;
        _ocr = ocr;
        _layout = layout;
        _sendPipeline = sendPipeline;
        _chatNavigation = chatNavigation;
        _reliable = reliable;
        _logger = logger;
    }

    public async Task<WhatsAppGroupBindingResolveResult> ResolveGroupBindingAsync(
        string groupName,
        int trustedClickScreenX = 0,
        int trustedClickScreenY = 0,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(groupName))
            return WhatsAppGroupBindingResolveResult.Failed(groupName, "Group name is empty.");

        var previousForeground = WhatsAppForegroundHelper.CaptureForegroundHandle();
        var winSparkHandle = WhatsAppForegroundHelper.CaptureWinSparkRestoreHandle();
        try
        {
            await _discoveryEngine.DiscoverAsync(cancellationToken).ConfigureAwait(false);

            var handle = _sidebarScanner.ResolveWhatsAppHandle();
            if (handle <= 0)
                return WhatsAppGroupBindingResolveResult.Failed(groupName, "WhatsApp window not found.");

            var result = await _reliable.OpenAndVerifyAsync(handle, groupName, cancellationToken).ConfigureAwait(false);
            if (result.Success)
            {
                var matched = string.IsNullOrWhiteSpace(result.MatchedName) ? groupName : result.MatchedName;
                StoreBinding(groupName, new BoundGroupTarget(
                    matched, trustedClickScreenX, trustedClickScreenY, "Reliable", ChatOpenInSession: true));
                _logger.LogInformation("[GroupSender] Verified '{Group}' via reliable engine", matched);
                return WhatsAppGroupBindingResolveResult.Resolved(
                    groupName, matched, trustedClickScreenX, trustedClickScreenY, "Reliable");
            }

            _logger.LogWarning("[GroupSender] Verify '{Group}' failed: {Reason}", groupName, result.Detail);
            return WhatsAppGroupBindingResolveResult.Failed(groupName, result.Detail);
        }
        finally
        {
            WhatsAppForegroundHelper.TryRestoreWinSpark(winSparkHandle, previousForeground);
        }
    }

    private async Task<WhatsAppGroupBindingResolveResult> ResolveGroupBindingCoreAsync(
        string groupName,
        int trustedClickScreenX,
        int trustedClickScreenY,
        CancellationToken cancellationToken)
    {
        await _discoveryEngine.DiscoverAsync(cancellationToken).ConfigureAwait(false);

        var handle = _sidebarScanner.ResolveWhatsAppHandle();
        if (handle <= 0)
            return WhatsAppGroupBindingResolveResult.Failed(groupName, "WhatsApp window not found.");

        _logger.LogInformation("[GroupSender] Verifying chat '{GroupName}' (conversation gate)", groupName);

        // Fast path: the chat is already the one on screen.
        var preOpen = await EvaluateGateAsync(handle, groupName, cancellationToken).ConfigureAwait(false);
        if (preOpen.IsTargetOpen)
        {
            var target = new BoundGroupTarget(groupName, trustedClickScreenX, trustedClickScreenY, "AlreadyOpen", ChatOpenInSession: true);
            StoreBinding(groupName, target);
            return WhatsAppGroupBindingResolveResult.Resolved(
                groupName, groupName, trustedClickScreenX, trustedClickScreenY, "AlreadyOpen");
        }

        // One open pass (search-first). The switcher opens fast; the gate is the sole
        // authority on whether the target is really open — so verify never runs the
        // multi-minute internal verification loop that used to fail on open chats.
        var opened = await _chatNavigation
            .OpenChatByNameAsync(
                handle, groupName, trustedClickScreenX, trustedClickScreenY,
                requireVerifiedOpen: false, cancellationToken)
            .ConfigureAwait(false);

        await Task.Delay(300, cancellationToken).ConfigureAwait(false);

        // Binding must be certain: accept only a confirmed TargetOpen (never compose-only).
        var confirmed = await EvaluateGateAsync(handle, groupName, cancellationToken).ConfigureAwait(false);
        if (!confirmed.IsTargetOpen)
        {
            var reason = confirmed.IsWrongChat
                ? $"A different chat is open ('{confirmed.ActiveChatName}') — could not open '{groupName}'."
                : opened.FailureReason.Length > 0
                    ? opened.FailureReason
                    : WhatsAppChatOpenFailureMessages.CouldNotOpenThread(groupName);

            _logger.LogWarning("[GroupSender] Verify '{Group}' failed: {Reason} (state={State})",
                groupName, reason, confirmed.State);
            return WhatsAppGroupBindingResolveResult.Failed(groupName, reason);
        }

        var matched = !string.IsNullOrWhiteSpace(opened.ChatName)
            ? opened.ChatName
            : confirmed.ActiveChatName ?? groupName;

        var clickX = opened.ClickScreenX > 0 ? opened.ClickScreenX : trustedClickScreenX;
        var clickY = opened.ClickScreenY > 0 ? opened.ClickScreenY : trustedClickScreenY;

        StoreBinding(groupName, new BoundGroupTarget(matched, clickX, clickY, opened.Strategy, ChatOpenInSession: true));

        _logger.LogInformation("[GroupSender] Verified '{Group}' open via {Strategy}", matched, opened.Strategy);

        return WhatsAppGroupBindingResolveResult.Resolved(groupName, matched, clickX, clickY, opened.Strategy);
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
            await _discoveryEngine.DiscoverAsync(cancellationToken).ConfigureAwait(false);

            var handle = _sidebarScanner.ResolveWhatsAppHandle();
            if (handle <= 0)
                return WhatsAppGroupSendResult.Failed("WhatsApp window not found.");

            var sendResult = await SendToGroupCoreAsync(groupName, messageText, cancellationToken)
                .ConfigureAwait(false);

            if (sendResult.Outcome != WhatsAppSendOutcome.Failed)
            {
                MarkChatOpenInSession(groupName);
                return sendResult;
            }

            ClearChatOpenInSession(groupName);
            return sendResult;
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

    public async Task<IReadOnlyList<WhatsAppSidebarChatInfo>> ListPickableChatsAsync(
        CancellationToken cancellationToken = default)
    {
        await _discoveryEngine.DiscoverAsync(cancellationToken).ConfigureAwait(false);
        var handle = _sidebarScanner.ResolveWhatsAppHandle();
        if (handle <= 0)
            return [];

        return await _chatNavigation
            .ListAllVisibleChatsAsync(handle, cancellationToken)
            .ConfigureAwait(false);
    }

    public (long WinSparkHandle, long PreviousForeground) CaptureBriefCaptureForegroundState() =>
        WhatsAppForegroundHelper.CaptureBriefCaptureForegroundState();

    public void RestoreWinSparkAfterBriefCapture(long winSparkHandle, long previousForeground = 0) =>
        WhatsAppForegroundHelper.RestoreWinSparkAfterBriefCapture(winSparkHandle, previousForeground);

    private enum TargetReadiness
    {
        Ready,
        WrongChat,
        NeedsReopen
    }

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

        switch (await AssessTargetReadinessAsync(handle, groupName, cancellationToken).ConfigureAwait(false))
        {
            case TargetReadiness.Ready:
                MarkChatOpenInSession(groupName);
                _logger.LogInformation("[GroupSender] '{Group}' active header confirmed — paste+Enter", groupName);
                var openResult = await SendAfterNavigationAsync(handle, groupName, messageText, cancellationToken)
                    .ConfigureAwait(false);
                if (openResult.Outcome == WhatsAppSendOutcome.Delivered)
                    MarkChatOpenInSession(groupName);
                else if (openResult.Outcome == WhatsAppSendOutcome.Failed)
                    ClearChatOpenInSession(groupName);
                return openResult;

            case TargetReadiness.WrongChat:
                _logger.LogInformation("[GroupSender] '{Group}' wrong chat on screen — reopen before send", groupName);
                ClearChatOpenInSession(groupName);
                return await ReopenAndSendAsync(handle, groupName, messageText, cancellationToken).ConfigureAwait(false);

            default:
                _logger.LogInformation("[GroupSender] '{Group}' target header not confirmed — reopen before send", groupName);
                ClearChatOpenInSession(groupName);
                return await ReopenAndSendAsync(handle, groupName, messageText, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task<WhatsAppGroupSendResult> ReopenAndSendAsync(
        long handle,
        string groupName,
        string messageText,
        CancellationToken cancellationToken)
    {
        BoundGroups.TryGetValue(NormalizeGroupKey(groupName), out var preferredBinding);
        var preferred = preferredBinding ?? new BoundGroupTarget(groupName, 0, 0, "VerifiedName");

        if (!await TryEnsureTargetChatOpenAsync(handle, groupName, preferred, cancellationToken).ConfigureAwait(false))
        {
            return WhatsAppGroupSendResult.Failed(
                _lastReopenFailureDetail ?? WhatsAppChatOpenFailureMessages.CouldNotOpenThread(groupName));
        }

        var result = await SendAfterNavigationAsync(handle, groupName, messageText, cancellationToken).ConfigureAwait(false);
        if (result.Outcome == WhatsAppSendOutcome.Delivered)
            MarkChatOpenInSession(groupName);
        else if (result.Outcome == WhatsAppSendOutcome.Failed)
            ClearChatOpenInSession(groupName);
        return result;
    }

    /// <summary>
    /// Right-pane header only — sidebar/search name hits never count as target open.
    /// </summary>
    private async Task<TargetReadiness> AssessTargetReadinessAsync(
        long handle,
        string groupName,
        CancellationToken cancellationToken)
    {
        var expected = ResolveExpectedChatName(groupName);

        if (IsWrongChatOpenLight(handle, expected))
            return TargetReadiness.WrongChat;

        if (IsTargetOpenLight(handle, expected))
            return TargetReadiness.Ready;

        var snap = await WhatsAppFullWindowScreenOcr.CaptureAsync(_capture, _ocr, handle, cancellationToken)
            .ConfigureAwait(false);
        if (snap is null)
            return TargetReadiness.NeedsReopen;

        if (WhatsAppFullWindowScreenOcr.ShowsActiveDifferentChat(snap, expected))
            return TargetReadiness.WrongChat;

        if (WhatsAppFullWindowScreenOcr.LooksLikeChatListWithoutConversation(snap))
            return TargetReadiness.NeedsReopen;

        var composeVisible = WhatsAppConversationStateHelper.HasVisibleComposeInput(handle);
        if (WhatsAppFullWindowScreenOcr.ConfirmsActiveConversationHeader(snap, expected, composeVisible))
            return TargetReadiness.Ready;

        return TargetReadiness.NeedsReopen;
    }

    private string ResolveExpectedChatName(string groupName)
    {
        if (BoundGroups.TryGetValue(NormalizeGroupKey(groupName), out var bound) &&
            !string.IsNullOrWhiteSpace(bound.ChatName))
        {
            return bound.ChatName;
        }

        return groupName;
    }

    /// <summary>
    /// Live proof the target conversation is on screen — active header only.
    /// </summary>
    private async Task<bool> IsLiveTargetConversationOpenAsync(
        long handle,
        string groupName,
        CancellationToken cancellationToken)
    {
        if (await IsEmptyWelcomePanelAsync(handle, cancellationToken).ConfigureAwait(false))
            return false;

        var snap = await WhatsAppFullWindowScreenOcr.CaptureAsync(_capture, _ocr, handle, cancellationToken)
            .ConfigureAwait(false);
        if (snap is null)
            return false;

        var composeReady = WhatsAppConversationStateHelper.HasVisibleComposeInput(handle) ||
                           WhatsAppConversationStateHelper.WaitForVisibleComposeInput(handle, 1200);

        return WhatsAppFullWindowScreenOcr.LiveConversationReadyForStrictHeaderPaste(snap, groupName, composeReady);
    }

    private async Task<bool> IsActiveConversationHeaderConfirmedAsync(
        long handle,
        string groupName,
        CancellationToken cancellationToken)
    {
        var expected = ResolveExpectedChatName(groupName);
        if (IsTargetOpenLight(handle, expected))
            return true;

        var snap = await WhatsAppFullWindowScreenOcr.CaptureAsync(_capture, _ocr, handle, cancellationToken)
            .ConfigureAwait(false);
        if (snap is null)
            return false;

        return WhatsAppFullWindowScreenOcr.ConfirmsActiveConversationHeader(
            snap,
            expected,
            WhatsAppConversationStateHelper.HasVisibleComposeInput(handle));
    }

    /// <summary>
    /// Opens the target chat when closed: cached sidebar click, then reliable search (same as verify).
    /// </summary>
    private async Task<bool> TryEnsureTargetChatOpenAsync(
        long handle,
        string groupName,
        BoundGroupTarget? preferredTarget,
        CancellationToken cancellationToken)
    {
        _lastReopenFailureDetail = null;

        // Cached sidebar click first — the fast reopen path when we have row coords.
        if (preferredTarget is not null &&
            preferredTarget.ClickScreenX > 0 &&
            preferredTarget.ClickScreenY > 0 &&
            WhatsAppConversationStateHelper.IsClickInChatListRegion(handle, preferredTarget.ClickScreenX, preferredTarget.ClickScreenY))
        {
            _logger.LogInformation("[GroupSender] '{Group}' reopen — cached sidebar click", groupName);
            if (WhatsAppMouseHelper.TryClickWhatsAppWindow(handle, preferredTarget.ClickScreenX, preferredTarget.ClickScreenY))
            {
                await Task.Delay(500, cancellationToken).ConfigureAwait(false);
                if (await IsActiveConversationHeaderConfirmedAsync(handle, groupName, cancellationToken)
                        .ConfigureAwait(false))
                {
                    StoreBinding(groupName, preferredTarget with { ChatOpenInSession = true });
                    return true;
                }
            }
            else
            {
                _logger.LogWarning("[GroupSender] '{Group}' sidebar click failed — falling back to search", groupName);
            }
        }

        var trustedX = preferredTarget?.ClickScreenX ?? 0;
        var trustedY = preferredTarget?.ClickScreenY ?? 0;
        if (preferredTarget is null &&
            BoundGroups.TryGetValue(NormalizeGroupKey(groupName), out var cached))
        {
            trustedX = cached.ClickScreenX;
            trustedY = cached.ClickScreenY;
        }

        _logger.LogInformation("[GroupSender] '{Group}' single reliable search-open for send", groupName);

        var reliableOpen = await _reliable.OpenAndVerifyAsync(handle, groupName, cancellationToken).ConfigureAwait(false);
        if (reliableOpen.Success &&
            await IsActiveConversationHeaderConfirmedAsync(handle, groupName, cancellationToken).ConfigureAwait(false))
        {
            StoreBinding(groupName, new BoundGroupTarget(
                string.IsNullOrWhiteSpace(reliableOpen.MatchedName) ? groupName : reliableOpen.MatchedName,
                trustedX,
                trustedY,
                "ReliableSendReopen",
                ChatOpenInSession: true));
            return true;
        }

        if (reliableOpen.WrongChat)
        {
            _lastReopenFailureDetail =
                $"A different chat ('{reliableOpen.MatchedName}') is open — '{groupName}' could not be opened.";
            return false;
        }

        _logger.LogInformation("[GroupSender] '{Group}' reliable reopen missed — ChatNav fallback", groupName);

        // Fast open (returns after first navigation, no minutes-long internal retries).
        // The gate is the single authority on the result.
        var opened = await _chatNavigation
            .OpenChatByNameAsync(
                handle, groupName, trustedX, trustedY,
                requireVerifiedOpen: false, cancellationToken)
            .ConfigureAwait(false);

        var afterOpen = await EvaluateGateAsync(handle, groupName, cancellationToken).ConfigureAwait(false);

        // Hard-fail only when a DIFFERENT chat is open — never paste there.
        if (afterOpen.IsWrongChat)
        {
            _lastReopenFailureDetail =
                $"A different chat ('{afterOpen.ActiveChatName}') is open — '{groupName}' could not be opened.";
            _logger.LogWarning("[GroupSender] '{Group}' reopen failed — wrong chat '{Other}'",
                groupName, afterOpen.ActiveChatName);
            return false;
        }

        if (await IsActiveConversationHeaderConfirmedAsync(handle, groupName, cancellationToken).ConfigureAwait(false))
        {
            var matched = string.IsNullOrWhiteSpace(opened.ChatName) ? groupName : opened.ChatName;
            StoreBinding(groupName, new BoundGroupTarget(
                matched,
                opened.ClickScreenX > 0 ? opened.ClickScreenX : trustedX,
                opened.ClickScreenY > 0 ? opened.ClickScreenY : trustedY,
                opened.Strategy,
                ChatOpenInSession: true));
            return true;
        }

        // No target header confirmed — do not paste into an ambiguous chat.
        _lastReopenFailureDetail = reliableOpen.Detail.Length > 0
            ? reliableOpen.Detail
            : opened.FailureReason.Length > 0
                ? opened.FailureReason
                : WhatsAppChatOpenFailureMessages.ComposeNotReadyForSend(groupName);
        _logger.LogWarning("[GroupSender] '{Group}' reopen failed — no usable chat open (state={State})",
            groupName, afterOpen.State);
        return false;
    }

    /// <summary>
    /// True only when the conversation gate confirms the TARGET chat is open (header match,
    /// or compose visible with a header-band match). Routes through the single gate so the
    /// pre-paste guard, session check and post-send confirm all agree.
    /// </summary>
    private async Task<bool> TryConfirmTargetHeaderBeforePasteAsync(
        long handle,
        string groupName,
        CancellationToken cancellationToken) =>
        await IsActiveConversationHeaderConfirmedAsync(handle, groupName, cancellationToken).ConfigureAwait(false);

    private Task<bool> IsEmptyWelcomePanelAsync(long handle, CancellationToken cancellationToken) =>
        WhatsAppSidebarCaptureHelper.IsEmptyWelcomePanelAsync(_capture, _ocr, _layout, handle, cancellationToken);

    private async Task<bool> IsActiveWrongChatAsync(
        long handle,
        string groupName,
        CancellationToken cancellationToken)
    {
        var expected = ResolveExpectedChatName(groupName);
        if (IsWrongChatOpenLight(handle, expected))
            return true;

        var snap = await WhatsAppFullWindowScreenOcr.CaptureAsync(_capture, _ocr, handle, cancellationToken)
            .ConfigureAwait(false);
        if (snap is null)
            return false;

        return WhatsAppFullWindowScreenOcr.ShowsActiveDifferentChat(snap, expected);
    }

    private async Task<bool> IsWrongChatOpenAsync(
        long handle,
        string groupName,
        CancellationToken cancellationToken) =>
        await IsActiveWrongChatAsync(handle, groupName, cancellationToken).ConfigureAwait(false);

    /// <summary>
    /// Positive delivery evidence after paste+Enter.
    /// </summary>
    private async Task<bool> TryConfirmPositiveDeliveryAsync(
        long handle,
        string groupName,
        string messageText,
        bool pasteAttempted,
        bool enterDelivered,
        bool targetHeaderConfirmedBeforePaste,
        CancellationToken cancellationToken)
    {
        var expected = ResolveExpectedChatName(groupName);
        var explicitWrong = IsExplicitWrongChatOnScreen(handle, expected) ||
                            await IsActiveWrongChatAsync(handle, groupName, cancellationToken).ConfigureAwait(false);

        if (WhatsAppFetchSendOutcomeRules.TrustFetchRelayPasteDelivery(
                pasteAttempted,
                enterDelivered,
                explicitWrong,
                targetHeaderConfirmedBeforePaste))
        {
            _logger.LogInformation(
                "[GroupSender] '{Group}' delivery confirmed via paste+Enter",
                groupName);
            return true;
        }

        if (pasteAttempted && enterDelivered && explicitWrong)
            return false;

        // OCR fallback when paste did not complete in this run (non relay paths).
        foreach (var delayMs in new[] { 150, 350, 650 })
        {
            if (delayMs > 0)
                await Task.Delay(delayMs, cancellationToken).ConfigureAwait(false);

            var gate = await EvaluateGateAsync(handle, groupName, cancellationToken).ConfigureAwait(false);
            if (gate.IsWrongChat)
                return false;

            var chatConfirmed = gate.IsTargetOpen;
            var messageVisible = await IsSentMessageVisibleInRecentAreaAsync(handle, messageText, cancellationToken)
                .ConfigureAwait(false);

            if (messageVisible && chatConfirmed)
                return true;
        }

        return false;
    }

    /// <summary>UIA-only wrong-chat signal — fast check before OCR.</summary>
    private static bool IsWrongChatOpenLight(long handle, string groupName) =>
        IsExplicitWrongChatOnScreen(handle, groupName);

    private static bool IsTargetOpenLight(long handle, string groupName) =>
        WhatsAppConversationStateHelper.IsSendableConversationOpen(handle, groupName);

    /// <summary>UIA-only wrong-chat signal — fast and safe after paste+Enter.</summary>
    private static bool IsExplicitWrongChatOnScreen(long handle, string groupName)
    {
        var active = WhatsAppConversationStateHelper.GetActiveConversationTitle(handle);
        if (string.IsNullOrWhiteSpace(active))
            return false;
        if (WhatsAppChatNameRules.IsSystemOrListViewTitle(active))
            return false;
        if (!WhatsAppChatNameRules.IsLikelyChatName(active))
            return false;

        return !WhatsAppChatNameRules.ChatNamesMatch(groupName, active) &&
               !WhatsAppChatNameRules.OcrLikelyMatches(groupName, active) &&
               !WhatsAppFullWindowScreenOcr.NamesFuzzyMatch(groupName, active);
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

    private static Task<bool> EnsureWhatsAppForegroundForSendAsync(long handle, CancellationToken cancellationToken) =>
        WhatsAppForegroundHelper.EnsureWhatsAppForegroundAsync(
            handle,
            cancellationToken,
            maxAttempts: 5,
            settleDelayMs: 200);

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

        if (await IsActiveWrongChatAsync(handle, groupName, cancellationToken).ConfigureAwait(false))
        {
            ClearChatOpenInSession(groupName);
            return WhatsAppGroupSendResult.Failed(
                $"Wrong chat is open — expected '{groupName}'. Message was not sent.");
        }

        var targetHeaderConfirmed =
            await IsActiveConversationHeaderConfirmedAsync(handle, groupName, cancellationToken).ConfigureAwait(false);
        if (!targetHeaderConfirmed)
        {
            _logger.LogInformation(
                "[GroupSender] '{Group}' active header missing before paste — one reopen",
                groupName);
            if (!await TryEnsureTargetChatOpenAsync(handle, groupName, null, cancellationToken).ConfigureAwait(false))
            {
                ClearChatOpenInSession(groupName);
                return WhatsAppGroupSendResult.Failed(
                    _lastReopenFailureDetail ?? WhatsAppChatOpenFailureMessages.CouldNotOpenThread(groupName));
            }

            if (await IsActiveWrongChatAsync(handle, groupName, cancellationToken).ConfigureAwait(false))
            {
                ClearChatOpenInSession(groupName);
                return WhatsAppGroupSendResult.Failed(
                    $"Wrong chat is open — expected '{groupName}'. Message was not sent.");
            }

            targetHeaderConfirmed =
                await IsActiveConversationHeaderConfirmedAsync(handle, groupName, cancellationToken).ConfigureAwait(false);
            if (!targetHeaderConfirmed)
            {
                ClearChatOpenInSession(groupName);
                return WhatsAppGroupSendResult.Failed(
                    $"Could not confirm '{groupName}' is open before paste — message was not sent.");
            }
        }

        // Empty welcome panel — extra reopen when nothing looks open.
        var emptyWelcome = await IsEmptyWelcomePanelAsync(handle, cancellationToken).ConfigureAwait(false);
        if (emptyWelcome)
        {
            _logger.LogInformation(
                "[GroupSender] '{Group}' empty welcome panel before paste — one reopen",
                groupName);
            if (!await TryEnsureTargetChatOpenAsync(handle, groupName, null, cancellationToken).ConfigureAwait(false))
            {
                ClearChatOpenInSession(groupName);
                return WhatsAppGroupSendResult.Failed(
                    $"No usable chat open for '{groupName}' — message was not sent.");
            }

            if (await IsActiveWrongChatAsync(handle, groupName, cancellationToken).ConfigureAwait(false))
            {
                ClearChatOpenInSession(groupName);
                return WhatsAppGroupSendResult.Failed(
                    $"Wrong chat is open — expected '{groupName}'. Message was not sent.");
            }

            targetHeaderConfirmed =
                await IsActiveConversationHeaderConfirmedAsync(handle, groupName, cancellationToken).ConfigureAwait(false);
            if (!targetHeaderConfirmed)
            {
                ClearChatOpenInSession(groupName);
                return WhatsAppGroupSendResult.Failed(
                    $"Could not confirm '{groupName}' is open before paste — message was not sent.");
            }
        }

        _logger.LogInformation("[GroupSender] Fetch paste+Enter for '{Group}'", groupName);

        WhatsAppKeyboardAutomation.DismissSearchPanel(handle);
        WhatsAppKeyboardAutomation.FocusComposeAreaForFetchRelay(handle);
        await Task.Delay(300, cancellationToken).ConfigureAwait(false);

        var session = CreateFetchSession(handle, groupName);
        var result = await _sendPipeline.SendForFetchRelayHeldForegroundAsync(session, messageText, cancellationToken)
            .ConfigureAwait(false);

        _logger.LogInformation(
            "[GroupSender] Pipeline: Sent={Sent}, Enter={Enter}, Status={Status}",
            result.Sent,
            result.EnterDelivered,
            result.Status);

        if (!result.Sent || !result.EnterDelivered)
        {
            ClearChatOpenInSession(groupName);
            var failure = string.IsNullOrWhiteSpace(result.Status)
                ? result.FailureReason.ToString()
                : result.Status;
            return WhatsAppGroupSendResult.Failed(failure);
        }

        var wrongAfter = await IsActiveWrongChatAsync(handle, groupName, cancellationToken).ConfigureAwait(false);
        if (wrongAfter)
        {
            ClearChatOpenInSession(groupName);
            _logger.LogWarning(
                "[GroupSender] '{Group}' wrong chat open after paste+Enter",
                groupName);
            return WhatsAppGroupSendResult.Failed(
                $"Wrong chat open after send — message may not have reached '{groupName}'.");
        }

        var positiveDelivery = await TryConfirmPositiveDeliveryAsync(
                handle, groupName, messageText, result.Sent, result.EnterDelivered, targetHeaderConfirmed, cancellationToken)
            .ConfigureAwait(false);

        var outcome = WhatsAppFetchSendOutcomeRules.ResolvePostPasteOutcome(
            result.Sent,
            result.EnterDelivered,
            wrongChatDetected: wrongAfter,
            positiveDeliveryEvidence: positiveDelivery);

        if (outcome == WhatsAppSendOutcome.Delivered)
            MarkChatOpenInSession(groupName);

        return outcome switch
        {
            WhatsAppSendOutcome.Delivered => WhatsAppGroupSendResult.Delivered(result.Status),
            WhatsAppSendOutcome.Unknown => WhatsAppGroupSendResult.Unknown(result.Status),
            _ => WhatsAppGroupSendResult.Failed("Send pipeline returned an unexpected failure state.")
        };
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
