using System.Diagnostics;
using WinSpark.AI.Agents.Communication;
using WinSpark.Domain.Interfaces.AI;
using WinSpark.Domain.Interfaces.Connectors;
using WinSpark.Domain.Interfaces.Engines;
using WinSpark.Domain.Models;
using WinSpark.Domain.Models.AI;
using WinSpark.Domain.Models.Connectors;
using WinSpark.Domain.Utilities;
using WinSpark.Infrastructure.Connectors.WhatsApp;
using WinSpark.Infrastructure.Native;

namespace WinSpark.Infrastructure.Services.WhatsApp;

public sealed class WhatsAppConversationPipelineService : IWhatsAppConversationPipelineService
{
    private static readonly TimeSpan AnalyzeCaptureCacheTtl = TimeSpan.FromSeconds(60);

    private readonly object _analyzeCacheLock = new();
    private WhatsAppConversationSession? _analyzeCaptureCache;
    private DateTime _analyzeCaptureCacheUtc;
    private long _analyzeCaptureCacheHandle;
    private string? _analyzeCaptureCacheChatId;
    private string? _lastOutgoingReplyDisplayTime;

    private readonly IWindowDiscoveryEngine _discoveryEngine;
    private readonly IChatFingerprintService _fingerprintService;
    private readonly IWhatsAppConversationSessionService _sessionService;
    private readonly IWhatsAppSendService _sendService;
    private readonly IConversationIntelligenceWorkflow _intelligenceWorkflow;
    private readonly WhatsAppOcrMessageExtractor _ocrExtractor;

    public WhatsAppConversationPipelineService(
        IWindowDiscoveryEngine discoveryEngine,
        IChatFingerprintService fingerprintService,
        IWhatsAppConversationSessionService sessionService,
        IWhatsAppSendService sendService,
        IConversationIntelligenceWorkflow intelligenceWorkflow,
        WhatsAppOcrMessageExtractor ocrExtractor)
    {
        _discoveryEngine = discoveryEngine;
        _fingerprintService = fingerprintService;
        _sessionService = sessionService;
        _sendService = sendService;
        _intelligenceWorkflow = intelligenceWorkflow;
        _ocrExtractor = ocrExtractor;
    }

    public async Task<WhatsAppConversationSession?> CaptureConversationAsync(
        string? chatId = null,
        long? windowHandle = null,
        CancellationToken cancellationToken = default,
        bool useCachedCaptureIfFresh = true)
    {
        await _discoveryEngine.DiscoverAsync(cancellationToken).ConfigureAwait(false);
        var window = ResolveWhatsAppWindow(chatId, windowHandle);
        if (window is null)
            return null;

        var captureHandle = WhatsAppCaptureHandleResolver.Resolve(windowHandle ?? window.Handle);
        var resolvedChatId = !string.IsNullOrWhiteSpace(chatId)
            ? chatId
            : CommunicationWindowParser.ExtractConversationTitle(window.Title, "- WhatsApp");
        if (string.IsNullOrWhiteSpace(resolvedChatId) ||
            resolvedChatId.Equals("WhatsApp", StringComparison.OrdinalIgnoreCase))
        {
            resolvedChatId = window.Title;
        }

        if (useCachedCaptureIfFresh && TryGetAnalyzeCaptureCache(captureHandle, resolvedChatId, out var cached))
        {
            var cacheNote =
                $"\nUsing cached capture from {cached.CaptureTimestampUtc.ToLocalTime():yyyy-MM-dd HH:mm:ss}";
            var cachedSession = CopySession(cached, cached.CaptureTraceText + cacheNote, usedCachedCapture: true);
            _sessionService.Set(cachedSession);
            return cachedSession;
        }

        // Do not abort on UIA/title IsConversationOpen. WhatsApp WebView2 often keeps the HWND
        // title as "WhatsApp" and misses compose — screen OCR is the authority (same as send).
        // Home screen is rejected after OCR via LooksLikeEmptyConversationPanel below.

        var screenOcr = await _ocrExtractor.ExtractAsync(
            captureHandle,
            cancellationToken,
            waitForWebViewRender: !IsWhatsAppAlreadyForeground(captureHandle),
            requireForegroundFocus: true).ConfigureAwait(false);

        var regionWidth = screenOcr.Trace?.RegionBounds?.MessageAreaWidth ?? 0;
        var parsedMessages = screenOcr.Messages.ToList();
        if (screenOcr.LastOcr?.Lines.Count > 0 && regionWidth > 0)
        {
            var spatialMessages = WhatsAppOcrTextNormalizer.ExtractMessagesFromOcr(screenOcr.LastOcr, regionWidth);
            if (spatialMessages.Count > 0)
                parsedMessages = spatialMessages;
        }
        if (parsedMessages.Count == 0 && screenOcr.RawOcrText.Length > 0)
        {
            var synthetic = new Domain.Models.Vision.OcrExtractionResult
            {
                Success = true,
                Text = screenOcr.RawOcrText,
                Confidence = 50
            };
            parsedMessages = WhatsAppOcrTextNormalizer.ExtractMessagesFromOcr(synthetic, regionWidth);
            if (parsedMessages.Count == 0)
                parsedMessages = WhatsAppOcrFilterDiagnostics.ExtractRelaxedMessages(screenOcr.RawOcrText);
        }

        var messages = parsedMessages
            .Select(m => WhatsAppOcrQualityHelper.CleanMessageText(m.Text))
            .Where(t => !string.IsNullOrWhiteSpace(t) && !WhatsAppOcrQualityHelper.IsGarbageMessage(t))
            .ToList();
        var incomingMessages = parsedMessages
            .Where(m => m.Sender == MessageSender.Contact)
            .Select(m => WhatsAppOcrQualityHelper.CleanMessageText(m.Text))
            .Where(t => !string.IsNullOrWhiteSpace(t) && !WhatsAppOcrQualityHelper.IsGarbageMessage(t))
            .ToList();
        var incomingLine = WhatsAppOcrTextNormalizer.ExtractLatestIncomingMessage(
            screenOcr.RawOcrText, screenOcr.LastOcr, regionWidth);
        var latestSingle = !string.IsNullOrWhiteSpace(incomingLine)
            ? incomingLine
            : WhatsAppOcrQualityHelper.PickLatestIncomingFromThread(parsedMessages);
        if (string.IsNullOrWhiteSpace(latestSingle))
            latestSingle = WhatsAppOcrQualityHelper.ResolveLatestReplyTarget(parsedMessages, messages, incomingLine);

        // Address the whole trailing burst the chat partner sent since our last reply, not just the
        // last line/bubble — otherwise multi-message requests are answered only halfway.
        var latest = WhatsAppOcrQualityHelper.CombineLatestContactRun(parsedMessages);
        if (string.IsNullOrWhiteSpace(latest))
            latest = latestSingle;

        if (WhatsAppOcrQualityHelper.LooksLikeEmptyConversationPanel(screenOcr.RawOcrText) ||
            WhatsAppOcrQualityHelper.LooksLikeWhatsAppWelcomeButton(latest))
        {
            var skipped = BuildNoChatOpenSession(
                window,
                captureHandle,
                resolvedChatId,
                "WhatsApp home screen detected — click Open on an unread chat to capture messages.");
            _sessionService.Set(skipped);
            return skipped;
        }

        var spatialAlternate = WhatsAppOcrQualityHelper.CleanMessageText(incomingLine ?? string.Empty);
        var fingerprint = screenOcr.IsSuccess
            ? BuildQuickFingerprint(window, messages)
            : await _fingerprintService.CaptureAsync(window, cancellationToken).ConfigureAwait(false);
        var chatName = ResolveChatName(chatId, window, screenOcr.RawOcrText, fingerprint);
        var trace = screenOcr.Trace;
        var bounds = trace?.RegionBounds;
        var headerFromOcr = string.Empty;
        if (screenOcr.LastOcr is not null && bounds is { WindowWidth: > 0, WindowHeight: > 0 })
        {
            headerFromOcr = WhatsAppUnreadChatListParser.ReadConversationHeader(
                    screenOcr.LastOcr, bounds.WindowWidth, bounds.WindowHeight)
                ?? string.Empty;
        }

        var threadMessages = parsedMessages
            .Where(m => !string.IsNullOrWhiteSpace(WhatsAppOcrQualityHelper.CleanMessageText(m.Text)))
            .Where(m => !WhatsAppOcrQualityHelper.IsGarbageMessage(m.Text))
            .TakeLast(WhatsAppThreadHelper.DefaultMaxThreadMessages)
            .ToList();

        var incomingDisplayTime = WhatsAppOcrDisplayTimeExtractor.ExtractDisplayTimeForMessage(
            screenOcr.LastOcr, latestSingle, regionWidth);
        var outgoingDisplayTime = WhatsAppOcrDisplayTimeExtractor.ExtractLatestOutgoingDisplayTime(
                screenOcr.LastOcr, threadMessages, regionWidth)
            ?? _lastOutgoingReplyDisplayTime;

        string? processingSkipReason = null;
        if (!string.IsNullOrWhiteSpace(latest) &&
            !string.IsNullOrWhiteSpace(incomingDisplayTime) &&
            !string.IsNullOrWhiteSpace(outgoingDisplayTime) &&
            !WhatsAppDisplayTimeParser.IsIncomingNewerThanOutgoing(incomingDisplayTime, outgoingDisplayTime))
        {
            processingSkipReason = "Skipped — captured message is not newer than last reply";
        }

        var traceText = (trace?.ToDisplayText() ?? string.Empty) +
                        "\nCache stale — performing fresh capture" +
                        WhatsAppMessageSelectionTrace.Format(
                            parsedMessages,
                            latest,
                            !string.IsNullOrWhiteSpace(spatialAlternate) &&
                            !string.Equals(spatialAlternate, latest, StringComparison.OrdinalIgnoreCase)
                                ? spatialAlternate
                                : null) +
                        $"\nLatest incoming display time: {incomingDisplayTime ?? "(none)"}" +
                        $"\nLatest outgoing display time: {outgoingDisplayTime ?? "(none)"}" +
                        (processingSkipReason is not null ? $"\n{processingSkipReason}" : string.Empty);
        var failureReason = screenOcr.IsSuccess
            ? WhatsAppCaptureFailureReason.None
            : screenOcr.FailureReason;

        if (!string.IsNullOrWhiteSpace(outgoingDisplayTime))
            _lastOutgoingReplyDisplayTime = outgoingDisplayTime;

        var session = new WhatsAppConversationSession
        {
            ChatId = chatName,
            ChatName = chatName,
            WindowHandle = captureHandle,
            ProcessId = window.ProcessId,
            WindowTitle = window.Title,
            Fingerprint = fingerprint,
            CaptureTimestampUtc = DateTime.UtcNow,
            LastMessages = incomingMessages.Count > 0
                ? incomingMessages.TakeLast(10).ToList()
                : messages.TakeLast(10).ToList(),
            ThreadMessages = threadMessages,
            LatestMessage = latest,
            RawOcrText = screenOcr.RawOcrText,
            ParsedMessagesText = string.Join("\n", messages.TakeLast(10)),
            ChatHeader = !string.IsNullOrWhiteSpace(headerFromOcr) ? headerFromOcr : fingerprint.ChatName,
            ComposeAreaStatus = "Screen OCR (WebView2)",
            MessageCount = messages.Count,
            CaptureSource = screenOcr.Source,
            CaptureFailureReason = failureReason,
            CaptureTraceText = traceText,
            SavedCaptureImagePath = trace?.PrimarySavedImagePath,
            ProcessingSkipReason = processingSkipReason,
            LatestIncomingDisplayTime = incomingDisplayTime,
            LatestOutgoingDisplayTime = outgoingDisplayTime,
            UsedCachedCapture = false
        };

        _sessionService.Set(session);
        StoreAnalyzeCaptureCache(session, captureHandle, resolvedChatId);
        WhatsAppOperationTrace.Instance.BeforeFingerprint = fingerprint;
        return session;
    }

    public async Task<WhatsAppPipelineStepResult> InsertDraftAsync(
        string text,
        CancellationToken cancellationToken = default)
    {
        var session = _sessionService.Current;
        if (session is null)
            return Fail("NoSession — analyze conversation first.");

        var (valid, reason) = _sessionService.TryRevalidate();
        if (!valid)
            return Fail(reason);

        WhatsAppOperationTrace.Instance.BeforeFingerprint = session.Fingerprint;
        var result = await _sendService.InsertDraftWithTraceAsync(session, text, cancellationToken).ConfigureAwait(false);
        if (!result.DraftInserted)
            return Fail($"{result.FailureReason} — {result.Status}\n\n{result.Trace.ToDisplayText()}");

        return new WhatsAppPipelineStepResult
        {
            Success = true,
            Message = $"{result.Status}\n\n{result.Trace.ToDisplayText()}"
        };
    }

    public async Task<WhatsAppPipelineSendResult> ApproveAndSendAsync(
        string text,
        CancellationToken cancellationToken = default)
    {
        var session = _sessionService.Current;
        if (session is null)
            return SendFail("NoSession — analyze conversation first.", WhatsAppSendFailureReason.NoSession);

        var (valid, reason) = _sessionService.TryRevalidate();
        if (!valid)
            return SendFail(reason, WhatsAppSendFailureReason.NoSession);

        var draft = string.IsNullOrWhiteSpace(text)
            ? session.GeneratedReply
            : text.Trim();

        if (string.IsNullOrWhiteSpace(draft))
            return SendFail("No approved draft text in session.", WhatsAppSendFailureReason.EmptyText);

        var result = await _sendService.SendWithTraceAsync(session, draft, cancellationToken).ConfigureAwait(false);
        if (result.Sent)
        {
            _lastOutgoingReplyDisplayTime = DateTime.Now.ToString("h:mm tt", System.Globalization.CultureInfo.InvariantCulture).ToLowerInvariant();
            ClearAnalyzeCaptureCache();
        }

        return new WhatsAppPipelineSendResult
        {
            Sent = result.Sent,
            Verified = result.Verified,
            DraftInserted = result.DraftInserted,
            EnterDelivered = result.EnterDelivered,
            MessageAppeared = result.MessageAppeared,
            FailureReason = result.FailureReason,
            TraceText = result.Trace.ToDisplayText(),
            Status = result.Status
        };
    }

    public async Task<WhatsAppE2EPipelineResult> RunEndToEndTestAsync(
        string? chatId = null,
        CancellationToken cancellationToken = default)
    {
        var session = await CaptureConversationAsync(
            chatId,
            cancellationToken: cancellationToken,
            useCachedCaptureIfFresh: false).ConfigureAwait(false);
        var capturePass = session is not null && session.IsCaptured;
        if (!capturePass)
        {
            var reason = session?.CaptureFailureReason.ToString() ?? "WindowNotFound";
            return new WhatsAppE2EPipelineResult
            {
                CapturePass = false,
                Status = $"Conversation not captured — {reason}",
                TraceText = session?.CaptureTraceText ?? string.Empty
            };
        }

        var contextPass = !string.IsNullOrWhiteSpace(session!.LatestMessage) && session.MessageCount >= 1;

        var bundle = await _intelligenceWorkflow.AnalyzeWhatsAppConversationAsync(session.ChatId, cancellationToken).ConfigureAwait(false);
        var reply = bundle.Reply.Body?.Trim() ?? string.Empty;
        var replyPass = !string.IsNullOrWhiteSpace(reply) &&
                        !reply.StartsWith("Active topic:", StringComparison.OrdinalIgnoreCase) &&
                        !bundle.Reply.IsLowQuality;

        if (!replyPass)
        {
            return new WhatsAppE2EPipelineResult
            {
                CapturePass = true,
                ContextPass = contextPass,
                ReplyPass = false,
                LatestMessage = session.LatestMessage,
                Status = bundle.Reply.Reasoning,
                TraceText = session.CaptureTraceText
            };
        }

        _sessionService.UpdateGeneratedReply(reply);
        var send = await ApproveAndSendAsync(reply, cancellationToken).ConfigureAwait(false);

        return new WhatsAppE2EPipelineResult
        {
            CapturePass = true,
            ContextPass = contextPass,
            ReplyPass = true,
            InsertPass = send.DraftInserted,
            SendPass = send.EnterDelivered && send.Sent,
            VerifyPass = send.Verified && send.MessageAppeared,
            GeneratedReply = reply,
            LatestMessage = session.LatestMessage,
            SendResult = new WhatsAppPipelineSendResult
            {
                Sent = send.Sent,
                Verified = send.Verified,
                DraftInserted = send.DraftInserted,
                EnterDelivered = send.EnterDelivered,
                MessageAppeared = send.MessageAppeared,
                FailureReason = send.FailureReason,
                TraceText = send.TraceText,
                Status = send.Status
            },
            Status = send.Status,
            TraceText = send.TraceText
        };
    }

    private static string ResolveChatName(
        string? chatId,
        WindowInfo window,
        string rawOcr,
        ChatFingerprint fingerprint)
    {
        if (!string.IsNullOrWhiteSpace(chatId) && !chatId.Equals("WhatsApp_Default", StringComparison.OrdinalIgnoreCase))
            return chatId.Trim();

        if (!string.IsNullOrWhiteSpace(fingerprint.ChatName) &&
            !fingerprint.ChatName.Equals("WhatsApp", StringComparison.OrdinalIgnoreCase))
            return fingerprint.ChatName;

        var fromOcr = WhatsAppMessageParser.ExtractChatName(rawOcr);
        if (!string.IsNullOrWhiteSpace(fromOcr))
            return fromOcr;

        var fromTitle = CommunicationWindowParser.ExtractConversationTitle(window.Title, "- WhatsApp");
        if (!string.IsNullOrWhiteSpace(fromTitle) && !fromTitle.Equals("WhatsApp", StringComparison.OrdinalIgnoreCase))
            return fromTitle;

        return "WhatsApp_Default";
    }

    private WindowInfo? ResolveWhatsAppWindow(string? chatId, long? preferredHandle = null)
    {
        var snapshot = _discoveryEngine.CurrentSnapshot;

        WindowInfo? ToWindowInfo(WindowInfo source, long resolvedHandle, string? titleOverride = null) =>
            new()
            {
                Handle = resolvedHandle,
                Title = titleOverride ?? source.Title,
                ProcessName = source.ProcessName,
                ProcessId = source.ProcessId,
                IsActive = source.IsActive
            };

        if (preferredHandle is > 0)
        {
            var fromSnapshot = snapshot?.Windows.FirstOrDefault(w => w.Handle == preferredHandle.Value);
            if (fromSnapshot is not null &&
                WhatsAppWindowTitles.IsObservationTarget(fromSnapshot.ProcessName, fromSnapshot.Title))
            {
                return ToWindowInfo(
                    fromSnapshot,
                    WhatsAppCaptureHandleResolver.Resolve(preferredHandle.Value),
                    fromSnapshot.Title);
            }
        }

        WindowInfo? titleMatch = null;
        if (snapshot is not null && !string.IsNullOrWhiteSpace(chatId) &&
            !chatId.Equals("WhatsApp_Default", StringComparison.OrdinalIgnoreCase))
        {
            var match = snapshot.Windows
                .Where(w => WhatsAppWindowTitles.IsObservationTarget(w.ProcessName, w.Title))
                .FirstOrDefault(w => w.Title.Contains(chatId, StringComparison.OrdinalIgnoreCase));
            if (match is not null)
            {
                titleMatch = ToWindowInfo(match, WhatsAppCaptureHandleResolver.Resolve(match.Handle));
            }
        }

        var bestObservation = snapshot?.Windows
            .Where(w => WhatsAppWindowTitles.IsObservationTarget(w.ProcessName, w.Title))
            .OrderByDescending(w => WhatsAppWindowTitles.ScoreObservationWindow(w.ProcessName, w.Title))
            .ThenByDescending(w => w.IsActive)
            .FirstOrDefault();

        if (titleMatch is not null)
            return titleMatch;

        if (bestObservation is not null)
        {
            return ToWindowInfo(
                bestObservation,
                WhatsAppCaptureHandleResolver.Resolve(bestObservation.Handle));
        }

        var main = FindByProcess();
        if (main is not null)
            return ToWindowInfo(main, WhatsAppCaptureHandleResolver.Resolve(main.Handle));

        return null;
    }

    private static WindowInfo? FindByProcess()
    {
        foreach (var name in WhatsAppProcessHelper.DesktopProcessNames)
        {
            var proc = Process.GetProcessesByName(name).FirstOrDefault(p => p.MainWindowHandle != IntPtr.Zero);
            if (proc is null)
                continue;

            return new WindowInfo
            {
                Handle = proc.MainWindowHandle.ToInt64(),
                ProcessId = proc.Id,
                Title = proc.MainWindowTitle,
                ProcessName = name,
                IsActive = true
            };
        }

        return null;
    }

    private static WhatsAppPipelineStepResult Fail(string message) =>
        new() { Success = false, Message = message };

    private bool TryGetAnalyzeCaptureCache(long windowHandle, string? chatId, out WhatsAppConversationSession session)
    {
        lock (_analyzeCacheLock)
        {
            if (_analyzeCaptureCache is null ||
                _analyzeCaptureCacheHandle != windowHandle ||
                DateTime.UtcNow - _analyzeCaptureCacheUtc > AnalyzeCaptureCacheTtl)
            {
                session = null!;
                return false;
            }

            if (!string.IsNullOrWhiteSpace(chatId) &&
                !string.IsNullOrWhiteSpace(_analyzeCaptureCacheChatId) &&
                !ChatIdsMatch(chatId, _analyzeCaptureCacheChatId))
            {
                session = null!;
                return false;
            }

            session = _analyzeCaptureCache;
            return true;
        }
    }

    private void StoreAnalyzeCaptureCache(WhatsAppConversationSession session, long windowHandle, string? chatId)
    {
        lock (_analyzeCacheLock)
        {
            _analyzeCaptureCache = session;
            _analyzeCaptureCacheUtc = DateTime.UtcNow;
            _analyzeCaptureCacheHandle = windowHandle;
            _analyzeCaptureCacheChatId = chatId;
        }
    }

    private void ClearAnalyzeCaptureCache()
    {
        lock (_analyzeCacheLock)
        {
            _analyzeCaptureCache = null;
            _analyzeCaptureCacheHandle = 0;
            _analyzeCaptureCacheChatId = null;
            _analyzeCaptureCacheUtc = DateTime.MinValue;
        }
    }

    private static bool ChatIdsMatch(string left, string right)
    {
        if (left.Equals(right, StringComparison.OrdinalIgnoreCase))
            return true;

        var leftChat = CommunicationWindowParser.ExtractConversationTitle(left, "- WhatsApp");
        var rightChat = CommunicationWindowParser.ExtractConversationTitle(right, "- WhatsApp");

        if (!string.IsNullOrWhiteSpace(leftChat) &&
            !string.IsNullOrWhiteSpace(rightChat) &&
            leftChat.Equals(rightChat, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return left.Contains(right, StringComparison.OrdinalIgnoreCase) ||
               right.Contains(left, StringComparison.OrdinalIgnoreCase);
    }

    private static WhatsAppConversationSession BuildNoChatOpenSession(
        WindowInfo window,
        long captureHandle,
        string chatId,
        string? reason = null)
    {
        var message = reason ??
                      "No chat open — keep an unread chat list visible, then click Open on a chat before capturing.";
        return new WhatsAppConversationSession
        {
            ChatId = chatId,
            ChatName = chatId,
            WindowHandle = captureHandle,
            ProcessId = window.ProcessId,
            WindowTitle = window.Title,
            CaptureTimestampUtc = DateTime.UtcNow,
            CaptureFailureReason = WhatsAppCaptureFailureReason.BlankCapture,
            CaptureTraceText = message,
            ProcessingSkipReason = message,
            ComposeAreaStatus = "NoConversationOpen"
        };
    }

    private static WhatsAppConversationSession CopySession(
        WhatsAppConversationSession source,
        string captureTraceText,
        bool usedCachedCapture) =>
        new()
        {
            ChatId = source.ChatId,
            ChatName = source.ChatName,
            WindowHandle = source.WindowHandle,
            ProcessId = source.ProcessId,
            WindowTitle = source.WindowTitle,
            Fingerprint = source.Fingerprint,
            CaptureTimestampUtc = source.CaptureTimestampUtc,
            LastMessages = source.LastMessages,
            ThreadMessages = source.ThreadMessages,
            LatestMessage = source.LatestMessage,
            GeneratedReply = source.GeneratedReply,
            RawOcrText = source.RawOcrText,
            ParsedMessagesText = source.ParsedMessagesText,
            ChatHeader = source.ChatHeader,
            ComposeAreaStatus = source.ComposeAreaStatus,
            MessageCount = source.MessageCount,
            CaptureSource = source.CaptureSource,
            CaptureFailureReason = source.CaptureFailureReason,
            CaptureTraceText = captureTraceText,
            SavedCaptureImagePath = source.SavedCaptureImagePath,
            ProcessingSkipReason = source.ProcessingSkipReason,
            LatestIncomingDisplayTime = source.LatestIncomingDisplayTime,
            LatestOutgoingDisplayTime = source.LatestOutgoingDisplayTime,
            UsedCachedCapture = usedCachedCapture
        };

    private static WhatsAppPipelineSendResult SendFail(string message, WhatsAppSendFailureReason reason) =>
        new()
        {
            Sent = false,
            Verified = false,
            FailureReason = reason,
            Status = message
        };

    private static bool IsWhatsAppAlreadyForeground(long captureHandle)
    {
        var boundsHandle = WhatsAppCaptureHandleResolver.ResolveCaptureBoundsHandle(captureHandle);
        if (boundsHandle <= 0)
            boundsHandle = captureHandle;

        return WhatsAppForegroundHelper.IsCaptureForegroundReady(
            boundsHandle,
            NativeMethods.GetForegroundWindow());
    }

    private static ChatFingerprint BuildQuickFingerprint(WindowInfo window, IReadOnlyList<string> messages) =>
        new()
        {
            ChatName = CommunicationWindowParser.ExtractConversationTitle(window.Title, "- WhatsApp"),
            WindowTitle = window.Title,
            LastMessage = messages.LastOrDefault() ?? string.Empty,
            RecentMessages = messages.TakeLast(5).ToList(),
            RecentSender = CommunicationWindowParser.ExtractConversationTitle(window.Title, "- WhatsApp"),
            ActivityState = "OcrCapture",
            CapturedAtUtc = DateTime.UtcNow
        };
}
