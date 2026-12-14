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
        CancellationToken cancellationToken = default,
        bool restoreWinSparkForeground = true)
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
            if (restoreWinSparkForeground)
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

        // Send contract (stable — do not bypass with session flags alone):
        //   wrong chat  → reopen
        //   gate/live OCR confirms target on screen → paste
        //   chat list / welcome / inconclusive → reopen (reliable engine, same as verify)
        var gate = await EvaluateGateAsync(handle, groupName, cancellationToken).ConfigureAwait(false);

        if (!gate.IsWrongChat &&
            await IsLiveTargetConversationOpenAsync(handle, groupName, cancellationToken).ConfigureAwait(false))
        {
            MarkChatOpenInSession(groupName);
            _logger.LogInformation(
                "[GroupSender] '{Group}' paste+Enter (live screen confirmed)",
                groupName);
            var openResult = await SendAfterNavigationAsync(
                    handle, groupName, messageText, targetConfirmedBeforePaste: true, cancellationToken)
                .ConfigureAwait(false);
            if (openResult.Outcome == WhatsAppSendOutcome.Delivered)
                MarkChatOpenInSession(groupName);
            else if (openResult.Outcome == WhatsAppSendOutcome.Failed)
                ClearChatOpenInSession(groupName);
            return openResult;
        }

        // Not the target on screen — reopen exactly once (cached sidebar click, else one search).
        _logger.LogInformation("[GroupSender] '{Group}' not open (state={State}) — single reopen before send",
            groupName, gate.State);
        ClearChatOpenInSession(groupName);

        BoundGroups.TryGetValue(NormalizeGroupKey(groupName), out var preferredBinding);
        var preferred = preferredBinding ?? new BoundGroupTarget(groupName, 0, 0, "VerifiedName");

        if (!await TryEnsureTargetChatOpenAsync(handle, groupName, preferred, cancellationToken).ConfigureAwait(false))
        {
            return WhatsAppGroupSendResult.Failed(
                _lastReopenFailureDetail ?? WhatsAppChatOpenFailureMessages.CouldNotOpenThread(groupName));
        }

        var result = await SendAfterNavigationAsync(
                handle, groupName, messageText, targetConfirmedBeforePaste: true, cancellationToken)
            .ConfigureAwait(false);
        if (result.Outcome == WhatsAppSendOutcome.Delivered)
            MarkChatOpenInSession(groupName);
        else if (result.Outcome == WhatsAppSendOutcome.Failed)
            ClearChatOpenInSession(groupName);
        return result;
    }

    /// <summary>
    /// Live proof the target conversation is on screen right now.
    /// Session flags are never enough — user may have closed the chat since verify/send.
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

        var diagnostic = WhatsAppFullWindowScreenOcr.DiagnoseLiveConversationReadyForPaste(
            snap, groupName, composeReady);
        _logger.LogInformation(
            "[GroupSender] Live paste readiness for '{Group}': {Summary}",
            groupName,
            diagnostic.Summary);

        return diagnostic.ReadyForPaste;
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
        // Coords are historical screen points: after scroll/reorder they often hit another row.
        // On miss, invalidate them so search/ChatNav never re-click the same wrong point.
        var staleClickInvalidated = false;
        if (preferredTarget is not null &&
            preferredTarget.ClickScreenX > 0 &&
            preferredTarget.ClickScreenY > 0 &&
            WhatsAppConversationStateHelper.IsClickInChatListRegion(handle, preferredTarget.ClickScreenX, preferredTarget.ClickScreenY))
        {
            _logger.LogInformation("[GroupSender] '{Group}' reopen — cached sidebar click", groupName);
            if (WhatsAppMouseHelper.TryClickWhatsAppWindow(handle, preferredTarget.ClickScreenX, preferredTarget.ClickScreenY))
            {
                await Task.Delay(500, cancellationToken).ConfigureAwait(false);
                var afterClick = await EvaluateGateAsync(handle, groupName, cancellationToken).ConfigureAwait(false);
                if (afterClick.IsTargetOpen)
                {
                    StoreBinding(groupName, preferredTarget with { ChatOpenInSession = true });
                    return true;
                }

                staleClickInvalidated = true;
                InvalidateBindingClickCoords(groupName);
                _logger.LogInformation(
                    "[GroupSender] '{Group}' cached sidebar click missed TargetOpen — cleared stale coords (state={State})",
                    groupName,
                    afterClick.State);
            }
            else
            {
                staleClickInvalidated = true;
                InvalidateBindingClickCoords(groupName);
                _logger.LogWarning("[GroupSender] '{Group}' sidebar click failed — cleared coords, falling back to search", groupName);
            }
        }

        // Never pass invalidated/stale list coords into ChatNav (avoids a second wrong-row click).
        var trustedX = 0;
        var trustedY = 0;
        if (!staleClickInvalidated)
        {
            trustedX = preferredTarget?.ClickScreenX ?? 0;
            trustedY = preferredTarget?.ClickScreenY ?? 0;
            if (preferredTarget is null &&
                BoundGroups.TryGetValue(NormalizeGroupKey(groupName), out var cached))
            {
                trustedX = cached.ClickScreenX;
                trustedY = cached.ClickScreenY;
            }
        }

        _logger.LogInformation("[GroupSender] '{Group}' single reliable search-open for send", groupName);

        var reliableOpen = await _reliable.OpenAndVerifyAsync(handle, groupName, cancellationToken).ConfigureAwait(false);
        if (reliableOpen.Success)
        {
            var afterReliable = await EvaluateGateAsync(handle, groupName, cancellationToken).ConfigureAwait(false);
            if (afterReliable.IsWrongChat)
            {
                _lastReopenFailureDetail =
                    $"A different chat ('{afterReliable.ActiveChatName}') is open — '{groupName}' could not be opened.";
                return false;
            }

            // Keyboard search-open does not prove a stable Chats-list Y — do not keep old coords.
            StoreBinding(groupName, new BoundGroupTarget(
                string.IsNullOrWhiteSpace(reliableOpen.MatchedName) ? groupName : reliableOpen.MatchedName,
                0,
                0,
                "ReliableSendReopen",
                ChatOpenInSession: true));
            return true;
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

        // Accept only when the gate confirms the target chat itself. The gate's own
        // TargetOpen state already covers "compose visible + header/band match" (WebView2
        // header cases) — accepting on ComposeVisible alone (with no name confirmation)
        // would let a different chat's compose box pass as "open" whenever its header text
        // is ambiguous rather than clearly different. Compose alone is NEVER "open".
        if (afterOpen.IsTargetOpen)
        {
            var matched = string.IsNullOrWhiteSpace(opened.ChatName) ? groupName : opened.ChatName;
            var (cacheX, cacheY) = SidebarCacheCoordsFromOpen(opened.Strategy, opened.ClickScreenX, opened.ClickScreenY);
            StoreBinding(groupName, new BoundGroupTarget(
                matched,
                cacheX,
                cacheY,
                opened.Strategy,
                ChatOpenInSession: true));
            return true;
        }

        // No target, no compose, not wrong: genuinely nothing usable open.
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
        (await EvaluateGateAsync(handle, groupName, cancellationToken).ConfigureAwait(false)).IsTargetOpen;

    private Task<bool> IsEmptyWelcomePanelAsync(long handle, CancellationToken cancellationToken) =>
        WhatsAppSidebarCaptureHelper.IsEmptyWelcomePanelAsync(_capture, _ocr, _layout, handle, cancellationToken);

    private async Task<bool> IsWrongChatOpenAsync(
        long handle,
        string groupName,
        CancellationToken cancellationToken) =>
        (await EvaluateGateAsync(handle, groupName, cancellationToken).ConfigureAwait(false)).IsWrongChat;

    /// <summary>
    /// Positive delivery evidence: message text in recent area AND target chat header confirmed.
    /// </summary>
    private async Task<bool> TryConfirmPositiveDeliveryAsync(
        long handle,
        string groupName,
        string messageText,
        CancellationToken cancellationToken)
    {
        // Fast path: keyboard send already completed in this run. Confirm chat once and accept.
        var trace = WhatsAppOperationTrace.Instance;
        if (trace.SendTriggered &&
            trace.SendEvidenceComplete &&
            trace.LastSendUtc.HasValue &&
            DateTime.UtcNow - trace.LastSendUtc.Value < TimeSpan.FromSeconds(20))
        {
            var gate = await EvaluateGateAsync(handle, groupName, cancellationToken).ConfigureAwait(false);
            if (gate.IsWrongChat)
                return false;

            _logger.LogInformation(
                "[GroupSender] Delivery accepted via keyboard evidence for '{Group}' (gate state={State})",
                groupName,
                gate.State);
            return true;
        }

        // OCR fallback: bounded retries, one gate + one recent-area probe per attempt.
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

    /// <summary>
    /// Clears cached sidebar click points after a miss so the next reopen cannot hit a scrolled row.
    /// Preserves chat name / session flags.
    /// </summary>
    private static void InvalidateBindingClickCoords(string groupName)
    {
        var key = NormalizeGroupKey(groupName);
        if (!BoundGroups.TryGetValue(key, out var cached))
            return;
        BoundGroups[key] = cached with { ClickScreenX = 0, ClickScreenY = 0 };
    }

    /// <summary>
    /// Search-overlay row Y is not a stable Chats-list position — do not cache it for blind reopen clicks.
    /// </summary>
    internal static (int X, int Y) SidebarCacheCoordsFromOpen(string? strategy, int clickX, int clickY)
    {
        if (clickX <= 0 || clickY <= 0)
            return (0, 0);

        if (!string.IsNullOrWhiteSpace(strategy) &&
            strategy.Contains("Search", StringComparison.OrdinalIgnoreCase))
            return (0, 0);

        return (clickX, clickY);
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
        bool targetConfirmedBeforePaste,
        CancellationToken cancellationToken)
    {
        if (!await EnsureWhatsAppForegroundForSendAsync(handle, cancellationToken).ConfigureAwait(false))
            return WhatsAppGroupSendResult.Failed("WhatsApp not in foreground before send.");

        var headerConfirmed = targetConfirmedBeforePaste;

        // Phase 3: when live/reopen already confirmed the right-pane target, skip duplicate
        // wrong-chat + welcome OCR (saves ~10–20s). Post-paste wrong-chat guard stays.
        if (!headerConfirmed)
        {
            if (await IsWrongChatOpenAsync(handle, groupName, cancellationToken).ConfigureAwait(false))
            {
                ClearChatOpenInSession(groupName);
                return WhatsAppGroupSendResult.Failed(
                    $"Wrong chat is open — expected '{groupName}'. Message was not sent.");
            }

            var emptyWelcome = await IsEmptyWelcomePanelAsync(handle, cancellationToken).ConfigureAwait(false);
            if (emptyWelcome &&
                !await TryConfirmTargetHeaderBeforePasteAsync(handle, groupName, cancellationToken).ConfigureAwait(false))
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

                if (await IsWrongChatOpenAsync(handle, groupName, cancellationToken).ConfigureAwait(false))
                {
                    ClearChatOpenInSession(groupName);
                    return WhatsAppGroupSendResult.Failed(
                        $"Wrong chat is open — expected '{groupName}'. Message was not sent.");
                }

                headerConfirmed = true;
            }
        }
        else
        {
            _logger.LogInformation(
                "[GroupSender] '{Group}' pre-paste OCR skipped — target already confirmed",
                groupName);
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

        var wrongAfter = await IsWrongChatOpenAsync(handle, groupName, cancellationToken).ConfigureAwait(false);
        if (wrongAfter)
        {
            var gate = await EvaluateGateAsync(handle, groupName, cancellationToken).ConfigureAwait(false);
            if (!WhatsAppFullWindowScreenOcr.NamesFuzzyMatch(groupName, gate.ActiveChatName))
            {
                ClearChatOpenInSession(groupName);
                _logger.LogWarning(
                    "[GroupSender] '{Group}' wrong chat open after paste+Enter",
                    groupName);
                return WhatsAppGroupSendResult.Failed(
                    $"Wrong chat open after send — message may not have reached '{groupName}'.");
            }
        }

        // Phase 3: trust paste+Enter when Phase 2 already confirmed the right-pane header.
        // Avoids the ~30s OCR delivery loop that still yielded "delivery unconfirmed".
        var positiveDelivery = WhatsAppFetchSendOutcomeRules.TrustFetchRelayPasteDelivery(
            result.Sent,
            result.EnterDelivered,
            explicitWrongChatOnScreen: false,
            targetHeaderConfirmedBeforePaste: headerConfirmed);

        if (positiveDelivery)
        {
            _logger.LogInformation(
                "[GroupSender] Delivery accepted via paste+Enter trust for '{Group}'",
                groupName);
        }
        else
        {
            positiveDelivery = await TryConfirmPositiveDeliveryAsync(
                    handle, groupName, messageText, cancellationToken)
                .ConfigureAwait(false);
        }

        var outcome = WhatsAppFetchSendOutcomeRules.ResolvePostPasteOutcome(
            result.Sent,
            result.EnterDelivered,
            wrongChatDetected: false,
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
