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

namespace WinSpark.Infrastructure.Services.WhatsApp;

public sealed class WhatsAppConversationPipelineService : IWhatsAppConversationPipelineService
{
    private static readonly TimeSpan AnalyzeCaptureCacheTtl = TimeSpan.FromSeconds(30);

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
        var resolvedChatId = string.IsNullOrWhiteSpace(chatId) ? window.Title : chatId;

        if (useCachedCaptureIfFresh && TryGetAnalyzeCaptureCache(captureHandle, resolvedChatId, out var cached))
        {
            var cacheNote =
                $"\nUsing cached capture from {cached.CaptureTimestampUtc.ToLocalTime():yyyy-MM-dd HH:mm:ss}";
            var cachedSession = CopySession(cached, cached.CaptureTraceText + cacheNote, usedCachedCapture: true);
            _sessionService.Set(cachedSession);
            return cachedSession;
        }

        var screenOcr = await _ocrExtractor.ExtractAsync(captureHandle, cancellationToken).ConfigureAwait(false);
        var fingerprint = await _fingerprintService.CaptureAsync(window, cancellationToken).ConfigureAwait(false);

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

        var spatialAlternate = WhatsAppOcrQualityHelper.CleanMessageText(incomingLine ?? string.Empty);
        var chatName = ResolveChatName(chatId, window, screenOcr.RawOcrText, fingerprint);
        var trace = screenOcr.Trace;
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
            ChatHeader = fingerprint.ChatName,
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
            _lastOutgoingReplyDisplayTime = DateTime.Now.ToString("h:mm tt", System.Globalization.CultureInfo.InvariantCulture).ToLowerInvariant();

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
        var main = FindByProcess();
        var snapshot = _discoveryEngine.CurrentSnapshot;

        WindowInfo? titleMatch = null;
        if (snapshot is not null && !string.IsNullOrWhiteSpace(chatId) &&
            !chatId.Equals("WhatsApp_Default", StringComparison.OrdinalIgnoreCase))
        {
            titleMatch = snapshot.Windows.FirstOrDefault(w =>
                w.ProcessName.Contains("WhatsApp", StringComparison.OrdinalIgnoreCase) &&
                w.Title.Contains(chatId, StringComparison.OrdinalIgnoreCase));
        }

        if (preferredHandle is > 0)
        {
            var fromSnapshot = snapshot?.Windows.FirstOrDefault(w => w.Handle == preferredHandle.Value);
            if (fromSnapshot is not null)
            {
                return new WindowInfo
                {
                    Handle = WhatsAppCaptureHandleResolver.Resolve(preferredHandle.Value),
                    Title = string.IsNullOrWhiteSpace(fromSnapshot.Title) ? titleMatch?.Title ?? main?.Title ?? fromSnapshot.Title : fromSnapshot.Title,
                    ProcessName = fromSnapshot.ProcessName,
                    ProcessId = fromSnapshot.ProcessId,
                    IsActive = fromSnapshot.IsActive
                };
            }
        }

        if (main is not null)
        {
            return new WindowInfo
            {
                Handle = WhatsAppCaptureHandleResolver.Resolve(main.Handle),
                Title = titleMatch?.Title ?? main.Title,
                ProcessName = main.ProcessName,
                ProcessId = main.ProcessId,
                IsActive = titleMatch?.IsActive ?? main.IsActive
            };
        }

        if (snapshot is null)
            return null;

        return snapshot.Windows.FirstOrDefault(w =>
                   w.IsActive && w.ProcessName.Contains("WhatsApp", StringComparison.OrdinalIgnoreCase))
               ?? snapshot.Windows.FirstOrDefault(w =>
                   w.ProcessName.Contains("WhatsApp", StringComparison.OrdinalIgnoreCase))
               ?? titleMatch;
    }

    private static WindowInfo? FindByProcess()
    {
        var proc = Process.GetProcessesByName("WhatsApp").FirstOrDefault(p => p.MainWindowHandle != IntPtr.Zero);
        if (proc is null)
            return null;

        return new WindowInfo
        {
            Handle = proc.MainWindowHandle.ToInt64(),
            ProcessId = proc.Id,
            Title = proc.MainWindowTitle,
            ProcessName = "WhatsApp",
            IsActive = true
        };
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
                !chatId.Equals(_analyzeCaptureCacheChatId, StringComparison.OrdinalIgnoreCase))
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
}
