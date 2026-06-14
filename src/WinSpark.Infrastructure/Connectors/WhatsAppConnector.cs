using System.Windows.Automation;
using WinSpark.AI.Agents.Communication;
using WinSpark.Domain.Constants;
using WinSpark.Domain.Interfaces.Automation;
using WinSpark.Domain.Interfaces.Connectors;
using WinSpark.Domain.Interfaces.Engines;
using WinSpark.Domain.Interfaces.Repositories;
using WinSpark.Domain.Models;
using WinSpark.Domain.Models.Connectors;
using WinSpark.Infrastructure.Connectors.WhatsApp;
using WinSpark.Infrastructure.Native;

namespace WinSpark.Infrastructure.Connectors;

public sealed class WhatsAppConnector : IApplicationConnector
{
    public const string Id = WinSparkConstants.WhatsAppConnectorId;

    private static readonly object StickyUnreadLock = new();
    private static readonly TimeSpan StickyUnreadTtl = TimeSpan.FromMinutes(5);
    private static int _stickyProcessId;
    private static int _stickyUnreadChatCount;
    private static string _stickyUnreadChatsDisplay = string.Empty;
    private static DateTime _stickyUnreadUtc = DateTime.MinValue;

    private readonly IWindowDiscoveryEngine _discoveryEngine;
    private readonly IAutomationThreadManager _staManager;
    private readonly IUnifiedSelectorRepository _selectorRepository;
    private readonly INotificationMonitorConnector _notificationMonitor;
    private readonly IInputDetectionService _inputDetection;
    private readonly IChatFingerprintService _fingerprintService;
    private readonly IVerificationEvidenceEngine _verificationEngine;
    private readonly IWhatsAppOcrReader _ocrReader;
    private readonly IUnreadBadgeDetector _unreadBadgeDetector;

    public WhatsAppConnector(
        IWindowDiscoveryEngine discoveryEngine,
        IAutomationThreadManager staManager,
        IUnifiedSelectorRepository selectorRepository,
        INotificationMonitorConnector notificationMonitor,
        IInputDetectionService inputDetection,
        IChatFingerprintService fingerprintService,
        IVerificationEvidenceEngine verificationEngine,
        IWhatsAppOcrReader ocrReader,
        IUnreadBadgeDetector unreadBadgeDetector)
    {
        _discoveryEngine = discoveryEngine;
        _staManager = staManager;
        _selectorRepository = selectorRepository;
        _notificationMonitor = notificationMonitor;
        _inputDetection = inputDetection;
        _fingerprintService = fingerprintService;
        _verificationEngine = verificationEngine;
        _ocrReader = ocrReader;
        _unreadBadgeDetector = unreadBadgeDetector;
    }

    public string ConnectorId => Id;
    public string Platform => "WhatsApp";
    public bool IsAvailable => FindWhatsAppWindow() is not null;

    public async Task<ConnectorState> GetStateAsync(CancellationToken cancellationToken = default)
    {
        var window = FindWhatsAppWindow();
        if (window is null)
        {
            return new ConnectorState
            {
                Platform = Platform,
                IsConnected = false,
                Summary = "WhatsApp not running"
            };
        }

        var selectors = await GetOrderedSelectorsAsync(cancellationToken).ConfigureAwait(false);
        WhatsAppOperationTrace.Reset();

        if (!Services.WhatsApp.WhatsAppCaptureHandleResolver.IsUsableCaptureHandle(window.Handle))
        {
            return new ConnectorState
            {
                Platform = Platform,
                IsConnected = false,
                Summary = "WhatsApp window handle invalid — retry discovery."
            };
        }

        var uiState = await _staManager.InvokeAsync(() =>
        {
            if (window.Handle <= 0)
                return new WhatsAppUiAutomation.UiState("Unknown", string.Empty, 0, false, []);

            AutomationElement? root;
            try
            {
                root = AutomationElement.FromHandle(new IntPtr(window.Handle));
            }
            catch
            {
                return new WhatsAppUiAutomation.UiState("Unknown", string.Empty, 0, false, []);
            }

            if (root is null)
                return new WhatsAppUiAutomation.UiState("Unknown", string.Empty, 0, false, []);

            var state = WhatsAppUiAutomation.ReadUiState(root, window.Title);
            var compose = WhatsAppUiAutomation.FindComposeInput(root);
            if (compose is null && selectors.Count > 0)
                compose = FindInputBySelectors(root, selectors, window.Title);

            if (compose is not null)
            {
                WhatsAppOperationTrace.Instance.StrategyUsed = WhatsAppReadStrategies.SavedSelectors;
                return state with { InputAvailable = true };
            }

            return state;
        }, cancellationToken).ConfigureAwait(false);

        var unread = uiState.UnreadCount;
        if (unread == 0)
            unread = CommunicationWindowParser.ExtractUnreadCount(window.Title);
        if (unread == 0)
            unread = _notificationMonitor.EstimateWhatsAppUnread();

        var unreadChatCount = 0;
        var unreadChatsDisplay = string.Empty;
        try
        {
            var chatUnread = await _unreadBadgeDetector.DetectAsync(window, cancellationToken).ConfigureAwait(false);
            unreadChatCount = chatUnread.UnreadChatCount;
            if (unreadChatCount == 0 && chatUnread.UnreadChats.Count > 0)
                unreadChatCount = chatUnread.UnreadChats.Count;

            if (chatUnread.UnreadCount > unread)
                unread = chatUnread.UnreadCount;

            unreadChatsDisplay = FormatUnreadChatsDisplay(chatUnread.UnreadChats, unreadChatCount);
            ApplyStickyUnreadState(window.ProcessId, ref unreadChatCount, ref unreadChatsDisplay);
        }
        catch
        {
            ApplyStickyUnreadState(window.ProcessId, ref unreadChatCount, ref unreadChatsDisplay);
        }

        var latestNotification = (await _notificationMonitor.GetWhatsAppNotificationsAsync(1, cancellationToken).ConfigureAwait(false)).FirstOrDefault();
        var conversationTitle = WhatsAppChatDetector.ResolveContactName(
            window.Title,
            latestNotification?.Sender ?? latestNotification?.Title);
        var hasNotificationActivity = latestNotification is not null;
        var keyboardReady = uiState.WebViewLoaded &&
                            WhatsAppKeyboardAutomation.IsAvailable(window.Handle, uiState.WebViewLoaded);
        var inputAvailable = uiState.InputAvailable || keyboardReady;
        var chatOpen = WhatsAppChatDetector.HasActiveConversation(window.Title, inputAvailable) ||
                       (uiState.WebViewLoaded && (hasNotificationActivity || window.IsActive));

        var summary = uiState.State;
        if (WhatsAppChatDetector.IsGenericWhatsAppTitle(window.Title) && hasNotificationActivity)
        {
            var sender = latestNotification?.Sender ?? conversationTitle;
            summary = string.IsNullOrWhiteSpace(sender) || sender.Equals("WhatsApp", StringComparison.OrdinalIgnoreCase)
                ? "Message activity detected"
                : $"Activity — {sender}";
        }
        else if (keyboardReady && !uiState.InputAvailable && window.IsActive)
        {
            summary = "Chat panel active (keyboard path)";
        }

        return new ConnectorState
        {
            Platform = Platform,
            IsConnected = true,
            Summary = summary,
            Properties = new Dictionary<string, string>
            {
                ["App"] = Platform,
                ["State"] = uiState.State,
                ["UnreadCount"] = unread.ToString(),
                ["UnreadChatCount"] = unreadChatCount.ToString(),
                ["UnreadChats"] = unreadChatsDisplay,
                ["InputAvailable"] = inputAvailable.ToString(),
                ["KeyboardPathAvailable"] = keyboardReady.ToString(),
                ["ConversationTitle"] = conversationTitle,
                ["WindowTitle"] = window.Title,
                ["ReadStrategy"] = WhatsAppOperationTrace.Instance.StrategyUsed ?? WhatsAppReadStrategies.DirectUiAutomation,
                ["ChatOpen"] = chatOpen.ToString(),
                ["NotificationSender"] = latestNotification?.Sender ?? string.Empty,
                ["NotificationPreview"] = latestNotification?.Preview ?? string.Empty,
                ["NotificationId"] = latestNotification?.NotificationId ?? string.Empty,
                ["NotificationUtc"] = latestNotification?.ReceivedAtUtc.ToString("O") ?? string.Empty
            }
        };
    }

    public Task<IReadOnlyList<ConnectorEvent>> GetEventsAsync(int limit = 50, CancellationToken cancellationToken = default)
    {
        var window = FindWhatsAppWindow();
        if (window is null)
            return Task.FromResult<IReadOnlyList<ConnectorEvent>>([]);

        return Task.FromResult<IReadOnlyList<ConnectorEvent>>([
            new ConnectorEvent
            {
                EventType = "window.active",
                Summary = window.Title,
                OccurredAtUtc = DateTime.UtcNow
            }
        ]);
    }

    public async Task<ConnectorContent?> ReadContentAsync(string contentId, CancellationToken cancellationToken = default)
    {
        var window = FindWhatsAppWindow();
        if (window is null)
            return null;

        var selectors = await GetOrderedSelectorsAsync(cancellationToken).ConfigureAwait(false);
        WhatsAppOperationTrace.Reset();

        var body = await _staManager.InvokeAsync(() =>
        {
            var root = AutomationElement.FromHandle(new IntPtr(window.Handle));
            if (root is null)
                return string.Empty;

            if (selectors.Count > 0)
            {
                var fromSelectors = ReadMessagesBySelectors(root, selectors)
                    .Where(WhatsAppUiAutomation.IsMeaningfulMessageContent)
                    .ToList();
                if (fromSelectors.Count > 0)
                {
                    WhatsAppOperationTrace.Instance.StrategyUsed = WhatsAppReadStrategies.SavedSelectors;
                    return string.Join("\n", fromSelectors.TakeLast(20));
                }
            }

            var messages = WhatsAppUiAutomation.FindMessagesDirect(root)
                .Where(WhatsAppUiAutomation.IsMeaningfulMessageContent)
                .ToList();
            if (messages.Count == 0)
                messages = WhatsAppUiAutomation.FindMessagesWebView(root);

            WhatsAppOperationTrace.Instance.StrategyUsed = messages.Count > 0
                ? WhatsAppReadStrategies.DirectUiAutomation
                : string.Empty;
            return messages.Count == 0 ? string.Empty : string.Join("\n", messages.TakeLast(20));
        }, cancellationToken).ConfigureAwait(false);

        if (string.IsNullOrWhiteSpace(body))
            return null;

        var title = WhatsAppUiAutomation.ExtractConversationTitle(window.Title);
        return new ConnectorContent
        {
            ContentId = contentId,
            Subject = title,
            Body = body,
            Sender = title
        };
    }

    public async Task<ConnectorSendResult> SendContentAsync(ConnectorSendRequest request, CancellationToken cancellationToken = default)
    {
        var window = FindWhatsAppWindow();
        if (window is null)
            return new ConnectorSendResult { Success = false, Message = "WhatsApp window not found." };

        var detection = await _inputDetection.FindInputAsync(window.Handle, window.Title, cancellationToken).ConfigureAwait(false);
        if (!detection.Found)
            return new ConnectorSendResult { Success = false, Message = detection.Message };

        WhatsAppOperationTrace.Reset();
        WhatsAppOperationTrace.Instance.StrategyUsed = detection.StrategyUsed;
        WhatsAppOperationTrace.Instance.SelectorUsed = detection.SelectorId;

        var selectors = await GetOrderedSelectorsAsync(cancellationToken).ConfigureAwait(false);
        var useKeyboard = detection.StrategyUsed == WhatsAppKeyboardAutomation.StrategyName;
        var inserted = await _staManager.InvokeAsync(() =>
        {
            if (useKeyboard)
            {
                var keyboardOk = WhatsAppKeyboardAutomation.InsertText(window.Handle, request.Body);
                if (keyboardOk)
                    WhatsAppOperationTrace.Instance.KeyboardInsertConfirmed = true;
                return keyboardOk;
            }

            var root = AutomationElement.FromHandle(new IntPtr(window.Handle));
            if (root is null)
                return false;

            var input = ResolveInputElement(root, window.Title, detection, selectors);
            if (input is null)
                return false;

            var ok = WhatsAppUiAutomation.InsertText(input, request.Body);
            if (ok)
                WhatsAppOperationTrace.Instance.UiaInsertConfirmed = true;
            return ok;
        }, cancellationToken).ConfigureAwait(false);

        WhatsAppOperationTrace.Instance.LastInsertedText = request.Body;
        if (useKeyboard)
            WhatsAppOperationTrace.Instance.UiaInsertConfirmed = false;

        if (!inserted)
            return new ConnectorSendResult { Success = false, Message = "Failed to insert message into WhatsApp input." };

        if (request.RequiresUserApproval)
        {
            return new ConnectorSendResult
            {
                Success = true,
                RequiresApproval = true,
                Message = "Message inserted into input. User approval required before sending."
            };
        }

        var sent = await _staManager.InvokeAsync(() =>
        {
            bool ok;
            if (useKeyboard)
            {
                ok = WhatsAppKeyboardAutomation.SendMessage(window.Handle);
            }
            else
            {
                var root = AutomationElement.FromHandle(new IntPtr(window.Handle));
                if (root is null)
                    return false;
                ok = WhatsAppUiAutomation.InvokeSend(root);
            }

            if (ok)
            {
                WhatsAppOperationTrace.Instance.SendTriggered = true;
                WhatsAppOperationTrace.Instance.LastSendUtc = DateTime.UtcNow;
            }
            return ok;
        }, cancellationToken).ConfigureAwait(false);

        return new ConnectorSendResult
        {
            Success = sent,
            RequiresApproval = false,
            Message = sent ? "Message sent via WhatsApp connector." : "Failed to send message."
        };
    }

    public async Task<ConnectorVerificationResult> VerifyActionAsync(string actionId, CancellationToken cancellationToken = default)
    {
        var text = WhatsAppOperationTrace.Instance.LastInsertedText;
        if (string.IsNullOrWhiteSpace(text))
        {
            return new ConnectorVerificationResult
            {
                Verified = false,
                Message = "No message to verify.",
                Level = 0,
                Confidence = 0
            };
        }

        var window = FindWhatsAppWindow();
        if (window is null)
        {
            return new ConnectorVerificationResult
            {
                Verified = false,
                Message = "WhatsApp window not available for verification.",
                Level = 0,
                Confidence = 0
            };
        }

        var selectors = await GetOrderedSelectorsAsync(cancellationToken).ConfigureAwait(false);
        if (await IsChatInputUnavailableAsync(window, selectors, cancellationToken).ConfigureAwait(false))
        {
            return new ConnectorVerificationResult
            {
                Verified = false,
                Message = "Open a chat in WhatsApp first",
                Level = 0,
                Confidence = 0
            };
        }

        var messageVisible = false;
        var notificationObserved = _notificationMonitor.GetWhatsAppNotifications(3).Count > 0;

        var chatContent = await _staManager.InvokeAsync(() =>
        {
            var root = AutomationElement.FromHandle(new IntPtr(window.Handle));
            if (root is null)
                return string.Empty;

            if (selectors.Count > 0)
            {
                var fromSelectors = ReadMessagesBySelectors(root, selectors);
                if (fromSelectors.Count > 0)
                    return string.Join("\n", fromSelectors);
            }

            var messages = WhatsAppUiAutomation.FindMessagesDirect(root);
            if (messages.Count == 0)
                messages = WhatsAppUiAutomation.FindMessagesWebView(root);
            return string.Join("\n", messages);
        }, cancellationToken).ConfigureAwait(false);

        messageVisible = chatContent.Contains(text, StringComparison.OrdinalIgnoreCase);

        const int VerifyOcrWaitMs = 2500;
        await Task.Delay(VerifyOcrWaitMs, cancellationToken).ConfigureAwait(false);

        var ocrContext = await _ocrReader.ReadConversationAsync(window, cancellationToken).ConfigureAwait(false);
        WhatsAppOperationTrace.Instance.LastOcrContext = ocrContext;
        var ocrMessageVisible = ocrContext.VisibleMessages.Any(m => m.Contains(text, StringComparison.OrdinalIgnoreCase)) ||
                                ocrContext.RawOcrText.Contains(text, StringComparison.OrdinalIgnoreCase);
        messageVisible |= ocrMessageVisible;
        WhatsAppOperationTrace.Instance.MessageVisibleInChat = messageVisible;

        var afterFingerprint = await _fingerprintService.CaptureAsync(window, cancellationToken).ConfigureAwait(false);
        WhatsAppOperationTrace.Instance.AfterFingerprint = afterFingerprint;

        var before = WhatsAppOperationTrace.Instance.BeforeFingerprint;
        var ocrSignals = new OcrVerificationSignals
        {
            OcrMessageVisible = ocrMessageVisible,
            OcrChatMatch = !string.IsNullOrWhiteSpace(before?.ChatName) &&
                           before.ChatName.Equals(ocrContext.ChatName, StringComparison.OrdinalIgnoreCase),
            OcrTimestampMatch = ocrContext.Timestamps.Count > 0,
            OcrContextMatch = !string.IsNullOrWhiteSpace(ocrContext.ChatName) && ocrContext.VisibleMessages.Count > 0,
            OcrConfidence = ocrContext.Confidence
        };

        var evidence = _verificationEngine.Evaluate(
            text,
            before,
            afterFingerprint,
            messageVisible,
            notificationObserved,
            WhatsAppOperationTrace.Instance.LastSendUtc,
            WhatsAppOperationTrace.Instance.ManualVerificationConfirmed,
            ocrSignals);

        WhatsAppOperationTrace.Instance.LastVerificationEvidence = evidence;
        WhatsAppOperationTrace.Instance.LastVerifyConfidence = evidence.ConfidenceScore / 100.0;
        WhatsAppOperationTrace.Instance.LastVerifyLevel = evidence.PassesThreshold
            ? VerificationLevels.MessageInChat
            : messageVisible ? VerificationLevels.SendTriggered : VerificationLevels.TextInserted;

        return new ConnectorVerificationResult
        {
            Verified = evidence.PassesThreshold,
            Message = evidence.PassesThreshold
                ? $"Verification passed ({evidence.ConfidenceScore}/100) — {evidence.Summary}"
                : $"Verification insufficient ({evidence.ConfidenceScore}/100) — {evidence.Summary}",
            Level = WhatsAppOperationTrace.Instance.LastVerifyLevel,
            Confidence = evidence.ConfidenceScore / 100.0
        };
    }

    private async Task<IReadOnlyList<UiControlSelector>> GetOrderedSelectorsAsync(CancellationToken cancellationToken)
    {
        await _selectorRepository.EnsureMigratedAsync(cancellationToken).ConfigureAwait(false);
        var records = await _selectorRepository.GetOrderedAsync(Id, cancellationToken: cancellationToken).ConfigureAwait(false);
        return records.Select(r => r.ToUiSelector()).ToList();
    }

    private static AutomationElement? FindInputBySelectors(
        AutomationElement root,
        IReadOnlyList<UiControlSelector> selectors,
        string windowTitle)
    {
        var requireCompose = WhatsAppChatDetector.IsGenericWhatsAppTitle(windowTitle);
        foreach (var selector in selectors)
        {
            var match = WhatsAppUiAutomation.FindBySelector(root, selector);
            if (match is null)
                continue;

            if (requireCompose && !WhatsAppUiAutomation.IsComposeInput(match))
                continue;

            if (!requireCompose)
            {
                var type = SafeGetControlType(match);
                if (type != ControlType.Edit && type != ControlType.Document &&
                    !selector.Name.Contains("message", StringComparison.OrdinalIgnoreCase))
                    continue;
            }

            WhatsAppOperationTrace.Instance.SelectorUsed = selector.SelectorId;
            return match;
        }

        return null;
    }

    private static List<string> ReadMessagesBySelectors(AutomationElement root, IReadOnlyList<UiControlSelector> selectors)
    {
        var messages = new List<string>();
        foreach (var selector in selectors)
        {
            var match = WhatsAppUiAutomation.FindBySelector(root, selector);
            if (match is null)
                continue;

            var text = WhatsAppUiAutomation.ReadInputText(match) ?? SafeGetName(match);
            if (string.IsNullOrWhiteSpace(text) || text.Length <= 1)
                continue;

            WhatsAppOperationTrace.Instance.SelectorUsed = selector.SelectorId;
            messages.Add(text.Trim());
        }

        return messages.Distinct().ToList();
    }

    private async Task<bool> IsChatInputUnavailableAsync(
        WindowInfo window,
        IReadOnlyList<UiControlSelector> selectors,
        CancellationToken cancellationToken)
    {
        if (WhatsAppChatDetector.TryGetCachedChatReady(window.Handle, out _))
            return false;

        if (!WhatsAppChatDetector.IsGenericWhatsAppTitle(window.Title))
            return false;

        return await _staManager.InvokeAsync(() =>
        {
            var root = AutomationElement.FromHandle(new IntPtr(window.Handle));
            if (root is null)
                return true;

            if (WhatsAppUiAutomation.FindComposeInput(root) is not null)
                return false;

            if (FindInputBySelectors(root, selectors, window.Title) is not null)
                return false;

            if (WhatsAppUiAutomation.HasWebView(root) &&
                WhatsAppKeyboardAutomation.IsAvailable(window.Handle, webViewLoaded: true))
                return false;

            return true;
        }, cancellationToken).ConfigureAwait(false);
    }

    private WindowInfo? FindWhatsAppWindow()
    {
        var snapshot = _discoveryEngine.CurrentSnapshot;
        if (snapshot is null)
            return null;

        var candidates = snapshot.Windows
            .Where(w => IsWhatsAppWindow(w) && !WinSpark.Domain.Utilities.WhatsAppWindowTitles.IsAuxiliary(w.Title))
            .OrderByDescending(w => w.IsActive)
            .ThenByDescending(w => WinSpark.Domain.Utilities.WhatsAppWindowTitles.ScoreChatWindow(w.Title))
            .ToList();

        foreach (var candidate in candidates)
        {
            var resolved = Services.WhatsApp.WhatsAppCaptureHandleResolver.Resolve(candidate.Handle);
            if (resolved <= 0)
                resolved = candidate.Handle;

            if (!Services.WhatsApp.WhatsAppCaptureHandleResolver.IsUsableCaptureHandle(resolved))
                continue;

            if (resolved == candidate.Handle)
                return candidate;

            return new WindowInfo
            {
                Handle = resolved,
                Title = candidate.Title,
                ProcessName = candidate.ProcessName,
                FriendlyName = candidate.FriendlyName,
                ProcessId = candidate.ProcessId,
                ExecutablePath = candidate.ExecutablePath,
                MemoryBytes = candidate.MemoryBytes,
                CpuPercent = candidate.CpuPercent,
                StartTimeUtc = candidate.StartTimeUtc,
                WindowState = candidate.WindowState,
                IsActive = candidate.IsActive
            };
        }

        foreach (var (handle, _) in Services.WhatsApp.WhatsAppCaptureHandleResolver.RankWhatsAppHandles(null))
        {
            if (!Services.WhatsApp.WhatsAppCaptureHandleResolver.IsUsableCaptureHandle(handle))
                continue;

            var processId = TryGetProcessIdForHandle(handle);
            return new WindowInfo
            {
                Handle = handle,
                ProcessName = "WhatsApp",
                Title = GetWindowTitleSafe(handle),
                ProcessId = processId,
                IsActive = NativeMethods.GetForegroundWindow().ToInt64() == handle
            };
        }

        return null;
    }

    private static int TryGetProcessIdForHandle(long handle)
    {
        try
        {
            NativeMethods.GetWindowThreadProcessId(new IntPtr(handle), out var pid);
            return (int)pid;
        }
        catch
        {
            return 0;
        }
    }

    private static string GetWindowTitleSafe(long handle)
    {
        try
        {
            var len = NativeMethods.GetWindowTextLength(new IntPtr(handle));
            if (len <= 0)
                return "WhatsApp";

            var sb = new System.Text.StringBuilder(len + 1);
            _ = NativeMethods.GetWindowText(new IntPtr(handle), sb, sb.Capacity);
            return string.IsNullOrWhiteSpace(sb.ToString()) ? "WhatsApp" : sb.ToString();
        }
        catch
        {
            return "WhatsApp";
        }
    }

    private static bool IsWhatsAppWindow(WindowInfo window) =>
        (window.ProcessName.Contains("WhatsApp", StringComparison.OrdinalIgnoreCase) ||
         (window.ProcessName.Contains("ApplicationFrameHost", StringComparison.OrdinalIgnoreCase) &&
          window.Title.Contains("WhatsApp", StringComparison.OrdinalIgnoreCase))) &&
        !WinSpark.Domain.Utilities.WhatsAppWindowTitles.IsAuxiliary(window.Title);

    private static string? SafeGetName(AutomationElement element)
    {
        try { return element.Current.Name; }
        catch { return null; }
    }

    private static ControlType? SafeGetControlType(AutomationElement element)
    {
        try { return element.Current.ControlType; }
        catch { return null; }
    }

    private static AutomationElement? ResolveInputElement(
        AutomationElement root,
        string windowTitle,
        InputDetectionResult detection,
        IReadOnlyList<UiControlSelector> selectors)
    {
        if (!string.IsNullOrWhiteSpace(detection.SelectorId))
        {
            var record = selectors.FirstOrDefault(s => s.SelectorId == detection.SelectorId);
            if (record is not null)
            {
                var match = WhatsAppUiAutomation.FindBySelector(root, record);
                if (match is not null)
                    return match;
            }
        }

        if (detection.StrategyUsed == "KnownAutomationId")
        {
            foreach (var autoId in new[] { "messageInput", "message-input", "compose-input", "input" })
            {
                var match = WhatsAppUiAutomation.FindBySelector(root, new UiControlSelector { AutomationId = autoId });
                if (match is not null)
                    return match;
            }
        }

        var compose = WhatsAppUiAutomation.FindComposeInput(root);
        if (compose is not null)
            return compose;

        if (selectors.Count > 0)
        {
            var fromSelectors = FindInputBySelectors(root, selectors, windowTitle);
            if (fromSelectors is not null)
                return fromSelectors;
        }

        return WhatsAppChatDetector.IsGenericWhatsAppTitle(windowTitle)
            ? null
            : WhatsAppUiAutomation.FindInputDirect(root) ?? WhatsAppUiAutomation.FindInputWebView(root);
    }

    private static void ApplyStickyUnreadState(int processId, ref int unreadChatCount, ref string unreadChatsDisplay)
    {
        lock (StickyUnreadLock)
        {
            if (unreadChatCount > 0 || !string.IsNullOrWhiteSpace(unreadChatsDisplay))
            {
                _stickyProcessId = processId;
                _stickyUnreadChatCount = unreadChatCount;
                _stickyUnreadChatsDisplay = unreadChatsDisplay;
                _stickyUnreadUtc = DateTime.UtcNow;
                return;
            }

            if (_stickyProcessId == processId &&
                _stickyUnreadChatCount > 0 &&
                DateTime.UtcNow - _stickyUnreadUtc <= StickyUnreadTtl)
            {
                unreadChatCount = _stickyUnreadChatCount;
                unreadChatsDisplay = _stickyUnreadChatsDisplay;
            }
        }
    }

    private static string FormatUnreadChatsDisplay(IReadOnlyList<WhatsAppSidebarChatInfo> chats, int totalChatCount)
    {
        if (chats.Count == 0 && totalChatCount <= 0)
            return string.Empty;

        var lines = chats
            .Select(c => $"• {c.ChatName} ({c.UnreadCount})")
            .ToList();

        if (totalChatCount > chats.Count)
            lines.Add($"• …and {totalChatCount - chats.Count} more not visible in list");

        return string.Join("\n", lines);
    }
}
