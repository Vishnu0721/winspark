using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Extensions.Logging;
using CommunityToolkit.Mvvm.Input;
using WinSpark.AI.Services.Conversation;
using WinSpark.Infrastructure.Connectors.WhatsApp;
using WinSpark.Domain.Entities;
using WinSpark.Domain.Interfaces.AI;
using WinSpark.Domain.Interfaces.Connectors;
using WinSpark.Domain.Models.AI;
using WinSpark.Domain.Utilities;
using CaptureFailureReason = WinSpark.Domain.Models.AI.WhatsAppCaptureFailureReason;

namespace WinSpark.App.ViewModels;

public partial class MainViewModel
{
    private IConversationIntelligenceWorkflow _conversationIntelligence = null!;
    private IConversationMemoryService _conversationMemory = null!;
    private IConversationReplyAnalyticsService _replyAnalytics = null!;
    private ConversationIntelligenceBundle? _activeIntelligenceBundle;
    private string _originalSuggestedReply = string.Empty;
    private bool _draftInsertedIntoWhatsApp;

    [ObservableProperty] private string _whatsAppLatestMessage = string.Empty;
    [ObservableProperty] private string _whatsAppChatName = string.Empty;
    [ObservableProperty] private string _whatsAppConversationAnalysis = "Run analysis to understand the latest message.";
    [ObservableProperty] private string _whatsAppDraftReplyText = string.Empty;
    [ObservableProperty] private bool _whatsAppDraftReplyIsReadOnly = true;
    [ObservableProperty] private string _whatsAppIntelligenceStatus = "Conversation intelligence ready — analysis requires user approval before send.";
    [ObservableProperty] private bool _isAnalyzingWhatsAppConversation;
    [ObservableProperty] private bool _showWhatsAppAiContext;
    [ObservableProperty] private string _whatsAppAiContextPreview = "Run analysis, then View AI Context to inspect prompts.";
    [ObservableProperty] private string _whatsAppReplyAnalyticsSummary = "Reply analytics: no data yet.";
    [ObservableProperty] private string _whatsAppActiveTopic = "—";
    [ObservableProperty] private string _whatsAppConversationHealth = "Run analysis to view conversation health.";
    [ObservableProperty] private string _whatsAppConversationState = "No conversation state yet.";
    [ObservableProperty] private string _whatsAppExtractionStatus = string.Empty;
    [ObservableProperty] private bool _showWhatsAppDiagnostics;
    [ObservableProperty] private string _whatsAppLatestMessagePreview = string.Empty;
    [ObservableProperty] private string _whatsAppAnalyzePipelineTrace = string.Empty;
    [ObservableProperty] private string _whatsAppAnalyzePipelineSummary = string.Empty;

    partial void OnWhatsAppLatestMessageChanged(string value)
    {
        WhatsAppLatestMessagePreview = WhatsAppOcrQualityHelper.TruncateForDisplay(value, 200);
        NotifyWhatsAppUnreadListUiChanged();
    }

    partial void OnWhatsAppDraftReplyTextChanged(string value)
    {
        NotifyWhatsAppUnreadListUiChanged();
        InsertWhatsAppDraftReplyCommand.NotifyCanExecuteChanged();
        ApproveAndSendWhatsAppReplyCommand.NotifyCanExecuteChanged();

        if (string.IsNullOrWhiteSpace(_originalSuggestedReply) ||
            string.Equals(value, _originalSuggestedReply, StringComparison.Ordinal))
            return;

        _ = RecordDraftEditedIfNeededAsync();
    }

    partial void OnIsAnalyzingWhatsAppConversationChanged(bool value)
    {
        InsertWhatsAppDraftReplyCommand.NotifyCanExecuteChanged();
        ApproveAndSendWhatsAppReplyCommand.NotifyCanExecuteChanged();
    }

    private bool CanUseWhatsAppDraftCommands() =>
        !string.IsNullOrWhiteSpace(WhatsAppDraftReplyText) && !IsAnalyzingWhatsAppConversation;

    public ObservableCollection<ConversationActionItemViewModel> WhatsAppExtractedActions { get; } = [];
    public ObservableCollection<ConversationAutomationSuggestionViewModel> WhatsAppAutomationSuggestions { get; } = [];
    public ObservableCollection<ConversationFollowUpItemViewModel> WhatsAppFollowUpSuggestions { get; } = [];

    private void InitializePhase9D(
        IConversationIntelligenceWorkflow conversationIntelligence,
        IConversationMemoryService conversationMemory,
        IConversationReplyAnalyticsService replyAnalytics)
    {
        _conversationIntelligence = conversationIntelligence;
        _conversationMemory = conversationMemory;
        _replyAnalytics = replyAnalytics;
    }

    [RelayCommand]
    private Task AnalyzeWhatsAppConversationAsync() =>
        RunSafeAsync(() => AnalyzeWhatsAppConversationCoreAsync(), msg => WhatsAppIntelligenceStatus = msg, "WhatsApp conversation analysis");

    private async Task AnalyzeWhatsAppConversationCoreAsync(string? explicitChatId = null, bool respectAwaitingSender = false)
    {
        var trace = new AnalyzePipelineTrace();
        await _dispatcher.InvokeAsync(() => IsAnalyzingWhatsAppConversation = true);
        try
        {
            await SyncWhatsAppActiveChatNameAsync().ConfigureAwait(false);

            var chatId = !string.IsNullOrWhiteSpace(explicitChatId)
                ? explicitChatId
                : GetCurrentWhatsAppChatId();

            var wasAwaitingSender = IsChatAwaitingSenderReply(chatId);
            if (respectAwaitingSender)
                await ReconcileAwaitingSenderRepliesAsync().ConfigureAwait(false);

            if (respectAwaitingSender && ShouldSkipAutoAnalyzeForAwaitingSender(chatId))
            {
                await _dispatcher.InvokeAsync(() =>
                    WhatsAppIntelligenceStatus =
                        $"Waiting for a new message from {chatId} before analyzing again.");
                return;
            }

            var captureHandle = ResolveSelectedWhatsAppHandle();

            if (captureHandle is > 0 && !WhatsAppConversationStateHelper.IsConversationOpen(captureHandle.Value))
            {
                await _dispatcher.InvokeAsync(() =>
                {
                    WhatsAppChatName = chatId;
                    WhatsAppIntelligenceStatus =
                        "No chat open in WhatsApp — click Open on an unread chat to capture messages.";
                    WhatsAppExtractionStatus =
                        "WhatsApp is on the home screen (Send document / Add contact). Open a chat first.";
                    WhatsAppLatestMessage = string.Empty;
                    WhatsAppDraftReplyText = string.Empty;
                });
                return;
            }

            await _dispatcher.InvokeAsync(() => WhatsAppChatName = chatId);

            var useFreshCapture = wasAwaitingSender && !IsChatAwaitingSenderReply(chatId);
            var session = await _whatsAppPipeline.CaptureConversationAsync(
                chatId,
                captureHandle,
                useCachedCaptureIfFresh: !useFreshCapture).ConfigureAwait(false);

            if (session?.UsedCachedCapture == true)
                _logger.LogInformation(
                    "Using cached capture from {Timestamp}",
                    session.CaptureTimestampUtc.ToLocalTime());
            else if (session is not null)
                _logger.LogInformation("Cache stale — performing fresh capture");

            if (session is null || !session.IsCaptured)
            {
                trace.Capture = "FAIL";
                trace.Parse = "SKIPPED";
                trace.Context = "SKIPPED";
                trace.GptRequest = "SKIPPED";
                trace.GptResponse = "SKIPPED";
                trace.ReplyValidation = "SKIPPED";
                trace.UiAssignment = "SKIPPED";
                trace.FailureReason = session is null
                    ? "CaptureFailed"
                    : session.CaptureFailureReason != CaptureFailureReason.None
                        ? session.CaptureFailureReason.ToString()
                        : string.IsNullOrWhiteSpace(session.RawOcrText)
                            ? "ParserRejectedAll"
                            : "LowQualityCapture";
                trace.MessageCount = session?.MessageCount ?? 0;
                await ApplyAnalyzePipelineTraceAsync(trace).ConfigureAwait(false);
                await _dispatcher.InvokeAsync(() =>
                {
                    WhatsAppLatestMessage = string.Empty;
                    WhatsAppDraftReplyText = string.Empty;
                    WhatsAppConversationState = "Conversation not captured.";
                    var failReason = session?.CaptureFailureReason ?? CaptureFailureReason.WindowNotFound;
                    WhatsAppCaptureFailureReason = failReason == CaptureFailureReason.None
                        ? "LowQualityCapture"
                        : failReason.ToString();
                    WhatsAppCaptureTraceText = session?.CaptureTraceText ?? string.Empty;
                    WhatsAppExtractionStatus = !string.IsNullOrWhiteSpace(session?.ProcessingSkipReason)
                        ? session.ProcessingSkipReason!
                        : $"Capture failed — {failReason}";
                    WhatsAppCaptureDebug = session is not null
                        ? BuildCaptureDebugText(session)
                        : "WhatsApp window not found. Open WhatsApp Desktop first.";
                });
                return;
            }

            trace.Capture = "PASS";
            trace.MessageCount = session.MessageCount;
            trace.LatestMessage = session.LatestMessage;
            trace.HistoryCount = session.LastMessages.Count;

            if (string.IsNullOrWhiteSpace(session.LatestMessage))
            {
                trace.Parse = "FAIL";
                trace.Context = "SKIPPED";
                trace.GptRequest = "SKIPPED";
                trace.GptResponse = "SKIPPED";
                trace.ReplyValidation = "SKIPPED";
                trace.UiAssignment = "SKIPPED";
                trace.FailureReason = "LatestMessageEmpty — Capture succeeded but LatestMessage is empty.";
                await ApplyAnalyzePipelineTraceAsync(trace).ConfigureAwait(false);
                await _dispatcher.InvokeAsync(() =>
                {
                    ApplySessionToCaptureDebug(session);
                    WhatsAppExtractionStatus = "Capture succeeded but LatestMessage is empty.";
                });
                return;
            }

            trace.Parse = "PASS";

            if (!string.IsNullOrWhiteSpace(session.ProcessingSkipReason))
            {
                trace.Context = "SKIPPED";
                trace.GptRequest = "SKIPPED";
                trace.GptResponse = "SKIPPED";
                trace.ReplyValidation = "SKIPPED";
                trace.UiAssignment = "SKIPPED";
                trace.FailureReason = session.ProcessingSkipReason;
                _logger.LogInformation("Analyze pipeline — {Reason}", session.ProcessingSkipReason);
                await ApplyAnalyzePipelineTraceAsync(trace).ConfigureAwait(false);
                await _dispatcher.InvokeAsync(() =>
                {
                    ApplySessionToCaptureDebug(session);
                    WhatsAppExtractionStatus = session.ProcessingSkipReason!;
                    WhatsAppLatestMessage = session.LatestMessage;
                    if (respectAwaitingSender)
                    {
                        WhatsAppAutoLoopStatus =
                            $"Auto queue — no new message from {chatId} yet. Waiting for sender reply…";
                    }
                });
                return;
            }

            if (respectAwaitingSender &&
                IsChatAwaitingSenderReply(chatId) &&
                !HasNewIncomingSinceReply(chatId, session.LatestMessage))
            {
                await _dispatcher.InvokeAsync(() =>
                {
                    ApplySessionToCaptureDebug(session);
                    WhatsAppExtractionStatus = "No new incoming message since your last reply.";
                    WhatsAppLatestMessage = session.LatestMessage;
                    WhatsAppAutoLoopStatus =
                        $"Auto queue — waiting for a new message from {chatId}…";
                });
                return;
            }

            if (IsChatAwaitingSenderReply(chatId) &&
                HasNewIncomingSinceReply(chatId, session.LatestMessage))
            {
                ClearChatAwaitingSenderReply(chatId);
            }

            if (!WhatsAppOcrQualityHelper.IsValidIncomingReplyTarget(session.LatestMessage))
            {
                var recovered = WhatsAppOcrQualityHelper.PickLatestChronologicalMessage(
                    session.LastMessages.Where(m => WhatsAppOcrQualityHelper.IsValidIncomingReplyTarget(m)));
                if (!string.IsNullOrWhiteSpace(recovered))
                {
                    session = new WhatsAppConversationSession
                    {
                        ChatId = session.ChatId,
                        ChatName = session.ChatName,
                        WindowHandle = session.WindowHandle,
                        ProcessId = session.ProcessId,
                        WindowTitle = session.WindowTitle,
                        Fingerprint = session.Fingerprint,
                        CaptureTimestampUtc = session.CaptureTimestampUtc,
                        LastMessages = session.LastMessages,
                        ThreadMessages = session.ThreadMessages,
                        LatestMessage = recovered,
                        GeneratedReply = session.GeneratedReply,
                        RawOcrText = session.RawOcrText,
                        ParsedMessagesText = session.ParsedMessagesText,
                        ChatHeader = session.ChatHeader,
                        ComposeAreaStatus = session.ComposeAreaStatus,
                        MessageCount = session.MessageCount,
                        CaptureSource = session.CaptureSource,
                        CaptureFailureReason = session.CaptureFailureReason,
                        CaptureTraceText = session.CaptureTraceText,
                        SavedCaptureImagePath = session.SavedCaptureImagePath,
                        ProcessingSkipReason = session.ProcessingSkipReason,
                        LatestIncomingDisplayTime = session.LatestIncomingDisplayTime,
                        LatestOutgoingDisplayTime = session.LatestOutgoingDisplayTime,
                        UsedCachedCapture = session.UsedCachedCapture
                    };
                    _whatsAppSession.Set(session);
                    trace.LatestMessage = recovered;
                }
            }

            await _dispatcher.InvokeAsync(() =>
            {
                ApplySessionToCaptureDebug(session);
                WhatsAppExtractionStatus = $"Captured {session.MessageCount} messages via {session.CaptureSource}";
                WhatsAppLatestMessage = session.LatestMessage;
            });

            _logger.LogInformation(
                "Analyze pipeline — Capture: PASS | latest={Latest}",
                Truncate(session.LatestMessage, 80));

            trace.Context = "PASS";
            trace.HistoryCount = session.ThreadMessages.Count > 0
                ? session.ThreadMessages.Count
                : session.LastMessages.Count;

            await _dispatcher.InvokeAsync(() =>
                WhatsAppIntelligenceStatus = "Captured — generating reply…");

            var workflowStarted = DateTime.UtcNow;
            var bundle = await _conversationIntelligence.AnalyzeWhatsAppConversationAsync(chatId).ConfigureAwait(false);
            _logger.LogInformation(
                "Analyze pipeline — workflow completed in {ElapsedMs}ms",
                (DateTime.UtcNow - workflowStarted).TotalMilliseconds);
            _activeIntelligenceBundle = bundle;

            var workflowTrace = bundle.PipelineTrace;
            trace.GptRequest = workflowTrace.GptRequest;
            trace.GptResponse = workflowTrace.GptResponse;
            trace.PromptLength = workflowTrace.PromptLength;
            trace.RequestSent = workflowTrace.RequestSent;
            trace.ResponseLength = workflowTrace.ResponseLength;
            trace.ResponsePreview = workflowTrace.ResponsePreview;

            trace.LatestMessage = string.IsNullOrWhiteSpace(bundle.Context.LatestMessage)
                ? session.LatestMessage
                : bundle.Context.LatestMessage;
            trace.MessageCount = Math.Max(trace.MessageCount, bundle.Context.PreviousMessages.Count + 1);

            _logger.LogInformation(
                "Analyze pipeline — workflow reply source={Source}, gpt={GptRequest}/{GptResponse}",
                bundle.Reply.Source,
                workflowTrace.GptRequest,
                workflowTrace.GptResponse);

            if (string.IsNullOrWhiteSpace(bundle.Context.LatestMessage) && string.IsNullOrWhiteSpace(session.LatestMessage))
            {
                trace.GptRequest = "SKIPPED";
                trace.GptResponse = "SKIPPED";
                trace.ReplyValidation = "SKIPPED";
                trace.UiAssignment = "SKIPPED";
                trace.FailureReason = "ContextEmpty";
                await ApplyAnalyzePipelineTraceAsync(trace).ConfigureAwait(false);
                return;
            }

            var replyBody = ReplyGenerationService.ExtractReplyText(bundle.Reply.Body).Trim();
            if (IsPromptFragmentReply(replyBody))
            {
                _logger.LogWarning("Reply generation returned prompt fragment — cleared draft");
                replyBody = string.Empty;
                trace.FailureReason = "ReplyRejected — prompt fragment";
            }

            var (replyOk, replyFail) = ReplyGenerationService.ValidateReplyBody(replyBody, session.LatestMessage);
            if (!replyOk)
            {
                var bundleBody = ReplyGenerationService.ExtractReplyText(bundle.Reply.Body).Trim();
                var (bundleOk, bundleFail) = ReplyGenerationService.ValidateReplyBody(bundleBody, session.LatestMessage);
                if (bundleOk)
                {
                    replyBody = bundleBody;
                    replyOk = true;
                    replyFail = string.Empty;
                    _logger.LogInformation("Using workflow reply after context GPT reply was rejected");
                }
                else if (string.IsNullOrWhiteSpace(replyFail))
                    replyFail = bundleFail;
            }

            if (!replyOk)
            {
                var emergency = ReplyGenerationService.BuildEmergencyReplyForMessage(
                    session.LatestMessage,
                    bundle.Analysis.Intent);
                var (emergencyOk, emergencyFail) = ReplyGenerationService.ValidateReplyBody(emergency, session.LatestMessage);
                if (!emergencyOk)
                    (emergencyOk, emergencyFail) = ReplyGenerationService.ValidateReplyBody(emergency);

                if (emergencyOk)
                {
                    replyBody = emergency;
                    replyOk = true;
                    replyFail = string.Empty;
                    _logger.LogInformation("Using emergency fallback reply after GPT and workflow replies were rejected");
                }
                else if (string.IsNullOrWhiteSpace(replyFail))
                    replyFail = emergencyFail;
            }

            trace.ReplyValidation = replyOk ? "PASS" : "FAIL";
            if (trace.ReplyValidation == "FAIL")
            {
                trace.FailureReason = string.IsNullOrWhiteSpace(bundle.Reply.Reasoning)
                    ? replyFail
                    : bundle.Reply.Reasoning;
                if (replyBody.Length > 0)
                {
                    trace.ResponsePreview = replyBody.Length <= 200 ? replyBody : replyBody[..200];
                    trace.DraftPreview = trace.ResponsePreview;
                }
                trace.UiAssignment = "SKIPPED";
                trace.DraftLength = 0;
                await ApplyAnalyzePipelineTraceAsync(trace).ConfigureAwait(false);
                await _dispatcher.InvokeAsync(() =>
                {
                    WhatsAppDraftReplyText = string.Empty;
                    UpdateAiContextPreview(bundle.PromptDebug);
                    UpdateAiDiagnostics(bundle.Diagnostics, bundle.PromptDebug);
                });
                return;
            }

            trace.DraftLength = replyBody.Length;
            trace.DraftPreview = replyBody.Length <= 80 ? replyBody : replyBody[..80] + "...";
            _whatsAppSession.UpdateGeneratedReply(replyBody);
            _originalSuggestedReply = replyBody;
            _draftInsertedIntoWhatsApp = false;
            _draftEditRecorded = false;

            _logger.LogInformation(
                "Reply generated ({Length} chars, source={Source}) → assigning to UI. DraftPreview={Preview}",
                replyBody.Length, bundle.Reply.Source, trace.DraftPreview);

            await _timelineService.RecordAsync(
                AutomationTimelineStage.ConversationDetected,
                $"Chat '{bundle.Context.ChatName}' — {Truncate(bundle.Context.LatestMessage, 80)}").ConfigureAwait(false);
            await _timelineService.RecordAsync(
                AutomationTimelineStage.IntentAnalyzed,
                $"Intent={bundle.Analysis.Intent}, Topic={bundle.Analysis.Topic}, Priority={bundle.Analysis.Priority}").ConfigureAwait(false);
            await _timelineService.RecordAsync(
                AutomationTimelineStage.DraftGenerated,
                Truncate(replyBody, 120)).ConfigureAwait(false);

            var state = bundle.State;
            var analysisText = $"Intent: {bundle.Analysis.Intent}\n" +
                               $"Topic: {bundle.Analysis.Topic}\n" +
                               $"Active topic: {state.ActiveTopic}\n" +
                               $"Sentiment: {bundle.Analysis.Sentiment}\n" +
                               $"Priority: {bundle.Analysis.Priority}\n" +
                               $"Action required: {(bundle.Analysis.ActionRequired ? "Yes" : "No")}\n" +
                               $"Open questions: {state.OpenQuestions.Count}\n" +
                               $"Open commitments: {state.Commitments.Count(c => c.Status == "Open")}\n" +
                               $"Waiting for user: {(state.WaitingForUser ? "Yes" : "No")}\n" +
                               $"Waiting for contact: {(state.WaitingForContact ? "Yes" : "No")}\n" +
                               $"Confidence: {bundle.Analysis.Confidence:P0}\n" +
                               $"Summary: {WhatsAppOcrQualityHelper.TruncateForDisplay(bundle.Analysis.Summary, 160)}";

            string? assignedDraft = null;
            await _dispatcher.InvokeAsync(() =>
            {
                WhatsAppChatName = bundle.Context.ChatName;
                WhatsAppLatestMessage = bundle.Context.LatestMessage;
                WhatsAppActiveTopic = state.ActiveTopic;
                WhatsAppConversationHealth = $"Risk: {state.Health.RiskLevel} | Pending: {state.Health.PendingItems} | Open questions: {state.Health.OpenQuestions} | Delay: {state.Health.ResponseDelay.TotalMinutes:F0}m";
                WhatsAppConversationState = BuildStateDisplay(state);
                WhatsAppConversationAnalysis = analysisText;
                WhatsAppDraftReplyText = replyBody;
                WhatsAppDraftReplyIsReadOnly = true;
                OnPropertyChanged(nameof(WhatsAppDraftReplyText));
                assignedDraft = WhatsAppDraftReplyText;
                WhatsAppExtractedActions.Clear();
                foreach (var action in bundle.Actions)
                    WhatsAppExtractedActions.Add(new ConversationActionItemViewModel(action));
                WhatsAppAutomationSuggestions.Clear();
                foreach (var suggestion in bundle.AutomationSuggestions)
                    WhatsAppAutomationSuggestions.Add(new ConversationAutomationSuggestionViewModel(suggestion));
                WhatsAppFollowUpSuggestions.Clear();
                foreach (var followUp in bundle.FollowUpSuggestions)
                    WhatsAppFollowUpSuggestions.Add(new ConversationFollowUpItemViewModel(followUp));
                UpdateAiContextPreview(bundle.PromptDebug);
                UpdateAiDiagnostics(bundle.Diagnostics, bundle.PromptDebug);
            });

            trace.UiAssignment = string.Equals(assignedDraft, replyBody, StringComparison.Ordinal) ? "PASS" : "FAIL";
            if (trace.UiAssignment == "FAIL")
                trace.FailureReason = "UiBindingFailed";

            trace.Capture = "PASS";
            await ApplyAnalyzePipelineTraceAsync(trace).ConfigureAwait(false);

            await _dispatcher.InvokeAsync(() =>
            {
                WhatsAppIntelligenceStatus = trace.UiAssignment == "PASS"
                    ? $"Analyzed at {DateTime.Now:HH:mm:ss} — draft ready ({bundle.Reply.Source}, {replyBody.Length} chars, not sent)."
                    : trace.FailureReason;
            });

            _ = RefreshReplyAnalyticsSummaryAsync();
            _ = RefreshAutomationTimelineAsync();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Analyze pipeline exception");
            trace.FailureReason = $"AnalyzeException — {ex.Message}";
            if (trace.Capture == "SKIPPED") trace.Capture = "FAIL";
            if (trace.Parse == "SKIPPED" && trace.Capture == "PASS") trace.Parse = "FAIL";
            trace.UiAssignment = "SKIPPED";
            await ApplyAnalyzePipelineTraceAsync(trace).ConfigureAwait(false);
        }
        finally
        {
            await _dispatcher.InvokeAsync(() => IsAnalyzingWhatsAppConversation = false);
        }
    }

    private async Task ApplyAnalyzePipelineTraceAsync(AnalyzePipelineTrace trace)
    {
        await _dispatcher.InvokeAsync(() =>
        {
            WhatsAppAnalyzePipelineSummary = trace.ToSummaryLine();
            WhatsAppAnalyzePipelineTrace = trace.ToDisplay();
            WhatsAppIntelligenceStatus = trace.ToSummaryLine();
            CommunicationsStatus = trace.ToSummaryLine();
            ShowWhatsAppDiagnostics = true;
        });
    }

    [RelayCommand]
    private Task ViewWhatsAppAiContextAsync() =>
        RunSafeAsync(async () =>
        {
            var debug = _activeIntelligenceBundle?.PromptDebug ?? _conversationIntelligence.GetLastPromptDebug();
            await _dispatcher.InvokeAsync(() =>
            {
                UpdateAiContextPreview(debug);
                ShowWhatsAppAiContext = !ShowWhatsAppAiContext;
            });
        }, msg => WhatsAppIntelligenceStatus = msg, "View AI context");

    [RelayCommand]
    private Task RefreshReplyAnalyticsAsync() =>
        RunSafeAsync(RefreshReplyAnalyticsSummaryAsync, msg => WhatsAppReplyAnalyticsSummary = msg, "Reply analytics");

    private async Task RefreshReplyAnalyticsSummaryAsync()
    {
        var summary = await _replyAnalytics.GetSummaryAsync().ConfigureAwait(false);
        await _dispatcher.InvokeAsync(() =>
            WhatsAppReplyAnalyticsSummary =
                $"Generated {summary.TotalGenerated} | Approved {summary.ApprovalRate:P0} | Edited {summary.EditRate:P0} | Rejected {summary.RejectRate:P0} | Duplicates {summary.DuplicateRate:P0}");
    }

    [RelayCommand(CanExecute = nameof(CanUseWhatsAppDraftCommands))]
    private Task InsertWhatsAppDraftReplyAsync() =>
        RunSafeAsync(InsertWhatsAppDraftReplyCoreAsync, msg => WhatsAppIntelligenceStatus = msg, "Insert draft reply");

    private async Task InsertWhatsAppDraftReplyCoreAsync()
    {
        if (string.IsNullOrWhiteSpace(WhatsAppDraftReplyText))
        {
            await _dispatcher.InvokeAsync(() => WhatsAppIntelligenceStatus = "No draft reply to insert.");
            return;
        }

        if (!string.Equals(WhatsAppDraftReplyText, _originalSuggestedReply, StringComparison.Ordinal) &&
            !string.IsNullOrWhiteSpace(_originalSuggestedReply))
        {
            await _timelineService.RecordAsync(
                AutomationTimelineStage.DraftEdited,
                "User edited draft before insert").ConfigureAwait(false);
        }

        var result = await _whatsAppPipeline.InsertDraftAsync(WhatsAppDraftReplyText).ConfigureAwait(false);
        _draftInsertedIntoWhatsApp = result.Success;
        _conversationMemory.RecordSuggestion(WhatsAppChatName, WhatsAppDraftReplyText);

        await _dispatcher.InvokeAsync(() =>
            WhatsAppIntelligenceStatus = result.Success
                ? "Draft inserted into WhatsApp input — review and use Approve & Send when ready."
                : $"Insert failed: {result.Message}");
    }

    [RelayCommand(CanExecute = nameof(CanUseWhatsAppDraftCommands))]
    private Task ApproveAndSendWhatsAppReplyAsync() =>
        RunSafeAsync(ApproveAndSendWhatsAppReplyCoreAsync, msg => WhatsAppIntelligenceStatus = msg, "Approve and send reply");

    private async Task ApproveAndSendWhatsAppReplyCoreAsync()
    {
        if (string.IsNullOrWhiteSpace(WhatsAppDraftReplyText))
        {
            await _dispatcher.InvokeAsync(() => WhatsAppIntelligenceStatus = "No reply text to send.");
            return;
        }

        await _timelineService.RecordAsync(
            AutomationTimelineStage.DraftApproved,
            Truncate(WhatsAppDraftReplyText, 120)).ConfigureAwait(false);

        await _dispatcher.InvokeAsync(() =>
            WhatsAppIntelligenceStatus = "Sending reply to WhatsApp…");

        var send = await _whatsAppPipeline.ApproveAndSendAsync(WhatsAppDraftReplyText).ConfigureAwait(false);
        MarkWhatsAppSendCompleted();
        await _dispatcher.InvokeAsync(ActivateWinSparkMainWindow);
        await _dispatcher.InvokeAsync(() => ApplySendResult(send));
        if (!send.Sent)
        {
            await _dispatcher.InvokeAsync(ActivateWinSparkMainWindow);
            await NotifyWhatsAppAutoLoopSendFailedAsync().ConfigureAwait(false);
            return;
        }

        var chatName = await _dispatcher.InvokeAsync(() => WhatsAppChatName);
        var repliedToMessage = await _dispatcher.InvokeAsync(() => WhatsAppLatestMessage);
        MarkChatAwaitingSenderReply(chatName, repliedToMessage);
        _logger.LogInformation(
            "WhatsApp reply sent to {ChatName} — verified={Verified}, status={Status}",
            chatName,
            send.Verified,
            send.Status);
        SuppressWhatsAppActivityHandling(TimeSpan.FromSeconds(90));

        var openBefore = _commitmentTracker.GetOpen(WhatsAppChatName).Count;
        _commitmentTracker.MarkCommitmentIfDetected(WhatsAppDraftReplyText, WhatsAppChatName);
        if (_commitmentTracker.GetOpen(WhatsAppChatName).Count > openBefore)
        {
            await _timelineService.RecordAsync(
                AutomationTimelineStage.CommitmentCreated,
                Truncate(WhatsAppDraftReplyText, 80)).ConfigureAwait(false);
        }

        await _timelineService.RecordAsync(
            AutomationTimelineStage.ReplySent,
            Truncate(WhatsAppDraftReplyText, 120)).ConfigureAwait(false);

        _conversationMemory.RecordSentReply(WhatsAppChatName, WhatsAppDraftReplyText);
        _conversationMemory.RecordApproval(WhatsAppChatName, WhatsAppDraftReplyText);

        await _replyAnalytics.RecordApprovedAsync(
            WhatsAppChatName,
            _originalSuggestedReply,
            WhatsAppDraftReplyText,
            _activeIntelligenceBundle?.Analysis.Intent ?? string.Empty).ConfigureAwait(false);

        await _timelineService.RecordAsync(
            send.Verified ? AutomationTimelineStage.ReplyVerified : AutomationTimelineStage.VerificationFailed,
            send.Status).ConfigureAwait(false);

        await _communicationSafetyService.LogAuditAsync(
            "whatsapp.reply.sent",
            $"User approved reply to '{WhatsAppChatName}': {Truncate(WhatsAppDraftReplyText, 80)} — verified={send.Verified}",
            CancellationToken.None).ConfigureAwait(false);

        _draftInsertedIntoWhatsApp = false;
        await RefreshReplyAnalyticsSummaryAsync().ConfigureAwait(false);
        await RefreshAutomationTimelineAsync().ConfigureAwait(false);
        await _dispatcher.InvokeAsync(() =>
        {
            WhatsAppDraftReplyText = string.Empty;
            RefreshBindingsFromThreadState(WhatsAppChatName);
            WhatsAppIntelligenceStatus = send.Verified
                ? $"Reply sent and verified at {DateTime.Now:HH:mm:ss}."
                : $"Unverified — {send.Status}";
        });

        if (send.Sent)
            await ContinueWhatsAppAutoLoopAfterSendAsync().ConfigureAwait(false);
    }

    [RelayCommand]
    private Task EditWhatsAppDraftReplyAsync() =>
        RunSafeAsync(async () =>
        {
            WhatsAppDraftReplyIsReadOnly = false;
            await _timelineService.RecordAsync(AutomationTimelineStage.DraftEdited, "User opened reply for editing").ConfigureAwait(false);
            await RefreshAutomationTimelineAsync().ConfigureAwait(false);
            await _dispatcher.InvokeAsync(() =>
                WhatsAppIntelligenceStatus = "Edit the suggested reply above, then Insert Draft or Approve & Send.");
        }, msg => WhatsAppIntelligenceStatus = msg, "Edit reply");

    [RelayCommand]
    private Task RejectWhatsAppDraftReplyAsync() =>
        RunSafeAsync(async () =>
        {
            if (!string.IsNullOrWhiteSpace(WhatsAppDraftReplyText))
                await _replyAnalytics.RecordRejectedAsync(WhatsAppChatName, WhatsAppDraftReplyText).ConfigureAwait(false);

            _activeIntelligenceBundle = null;
            _originalSuggestedReply = string.Empty;
            _draftInsertedIntoWhatsApp = false;
            await _dispatcher.InvokeAsync(() =>
            {
                WhatsAppDraftReplyText = string.Empty;
                WhatsAppDraftReplyIsReadOnly = true;
                WhatsAppIntelligenceStatus = "Draft rejected — run analysis again when ready.";
            });
            await RefreshReplyAnalyticsSummaryAsync().ConfigureAwait(false);
        }, msg => WhatsAppIntelligenceStatus = msg, "Reject draft");

    private bool _draftEditRecorded;

    private async Task RecordDraftEditedIfNeededAsync()
    {
        if (_draftEditRecorded)
            return;
        _draftEditRecorded = true;
        try
        {
            await _replyAnalytics.RecordEditedAsync(WhatsAppChatName, _originalSuggestedReply, WhatsAppDraftReplyText).ConfigureAwait(false);
            await _timelineService.RecordAsync(AutomationTimelineStage.DraftEdited, "User edited suggested reply").ConfigureAwait(false);
            await RefreshReplyAnalyticsSummaryAsync().ConfigureAwait(false);
            await RefreshAutomationTimelineAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to record draft edited timeline event");
        }
    }

    private void UpdateAiContextPreview(ConversationPromptDebugSnapshot? debug)
    {
        if (debug is null)
        {
            WhatsAppAiContextPreview = "No AI context captured yet — run Analyze Conversation first.";
            return;
        }

        WhatsAppAiContextPreview =
            $"Prompt size: {debug.TotalPromptChars} chars | Captured: {debug.CapturedAtUtc.ToLocalTime():HH:mm:ss}\n\n" +
            "=== Messages sent to GPT ===\n" +
            $"{debug.MessagesSnapshot}\n\n" +
            "=== Memory ===\n" +
            $"{debug.MemorySnapshot}\n\n" +
            "=== Action items ===\n" +
            $"{debug.ActionItemsSnapshot}\n\n" +
            "=== Conversation state ===\n" +
            $"{debug.StateSnapshot}\n\n" +
            "=== Analysis prompt ===\n" +
            $"[system]\n{debug.AnalysisSystemPrompt}\n\n[user]\n{debug.AnalysisUserPrompt}\n\n" +
            "=== Reply prompt ===\n" +
            $"[system]\n{debug.ReplySystemPrompt}\n\n[user]\n{debug.ReplyUserPrompt}";
    }

    private static string BuildStateDisplay(ConversationStateSnapshot state)
    {
        var lines = new List<string> { $"Active topic: {state.ActiveTopic}" };
        if (state.OpenQuestions.Count > 0)
            lines.Add("Open questions: " + string.Join("; ", state.OpenQuestions.Select(q => q.Question)));
        if (state.Commitments.Any(c => c.Status == "Open"))
            lines.Add("Commitments: " + string.Join("; ", state.Commitments.Where(c => c.Status == "Open").Select(c => c.Promise)));
        if (state.PendingTasks.Count > 0)
            lines.Add("Pending tasks: " + string.Join("; ", state.PendingTasks.Select(t => t.Task)));
        return string.Join("\n", lines);
    }

    private static string Truncate(string? text, int max) =>
        string.IsNullOrEmpty(text) ? string.Empty : text.Length <= max ? text : text[..max] + "…";

    private static bool IsPromptFragmentReply(string reply)
    {
        if (string.IsNullOrWhiteSpace(reply))
            return false;

        var normalized = reply.Trim();
        return normalized.StartsWith("Active topic:", StringComparison.OrdinalIgnoreCase) ||
               normalized.StartsWith("You are a professional", StringComparison.OrdinalIgnoreCase) ||
               normalized.StartsWith("Return JSON", StringComparison.OrdinalIgnoreCase) ||
               normalized.StartsWith("Intent hint:", StringComparison.OrdinalIgnoreCase);
    }

    private static string SanitizeDraftReply(string reply, string latestMessage, string intent)
    {
        if (string.IsNullOrWhiteSpace(reply) || IsPromptFragmentReply(reply))
            return string.IsNullOrWhiteSpace(latestMessage) ? string.Empty : BuildEmergencyReplyText(latestMessage, intent);

        var normalized = reply.Trim().ToLowerInvariant();
        if (normalized.StartsWith("active topic:", StringComparison.Ordinal) ||
            normalized.StartsWith("intent hint:", StringComparison.Ordinal) ||
            normalized.StartsWith("latest message from", StringComparison.Ordinal) ||
            normalized.StartsWith("return json only", StringComparison.Ordinal))
            return string.IsNullOrWhiteSpace(latestMessage) ? string.Empty : BuildEmergencyReplyText(latestMessage, intent);

        return reply;
    }

    private static string BuildEmergencyReplyText(string latestMessage, string intent)
    {
        if (string.IsNullOrWhiteSpace(latestMessage))
            return string.Empty;

        var lower = latestMessage.ToLowerInvariant();
        if (lower.Contains("invoice", StringComparison.Ordinal) || intent.Contains("Invoice", StringComparison.Ordinal))
            return "I'll send the latest invoice shortly.";
        if (lower.Contains("meeting", StringComparison.Ordinal) || lower.Contains("tomorrow", StringComparison.Ordinal))
            return "Tomorrow works — what time is best for you?";
        if (lower.Contains("morning", StringComparison.Ordinal) || lower.Contains("good morning", StringComparison.Ordinal))
            return "Good morning! How can I help you today?";
        if (lower.Contains("report", StringComparison.Ordinal))
            return "I'll prepare the report and send it over shortly.";
        if (lower.Contains("available", StringComparison.Ordinal))
            return "I'm available tomorrow afternoon — does 2 PM work for you?";

        var snippet = latestMessage.Trim().TrimEnd('.', '!', '?');
        if (snippet.Length > 48) snippet = snippet[..48] + "…";
        return $"Thanks for your message about {snippet.ToLowerInvariant()} — I'll get back to you shortly.";
    }
}

public sealed class ConversationFollowUpItemViewModel
{
    public ConversationFollowUpItemViewModel(ConversationFollowUpSuggestion suggestion)
    {
        SuggestionType = suggestion.SuggestionType;
        Title = suggestion.Title;
        Description = suggestion.Description;
    }

    public string SuggestionType { get; }
    public string Title { get; }
    public string Description { get; }
}

public sealed class ConversationActionItemViewModel
{
    public ConversationActionItemViewModel(ExtractedConversationAction action)
    {
        Task = action.Task;
        Deadline = action.Deadline ?? "—";
        ActionType = action.ActionType;
        Confidence = action.Confidence;
    }

    public string Task { get; }
    public string Deadline { get; }
    public string ActionType { get; }
    public double Confidence { get; }
}

public sealed class ConversationAutomationSuggestionViewModel
{
    public ConversationAutomationSuggestionViewModel(ConversationAutomationSuggestion suggestion)
    {
        Title = suggestion.Title;
        Description = suggestion.Description;
        TriggerHint = suggestion.TriggerHint;
        Confidence = suggestion.Confidence;
    }

    public string Title { get; }
    public string Description { get; }
    public string TriggerHint { get; }
    public double Confidence { get; }
}
