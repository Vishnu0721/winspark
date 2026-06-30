using System.Diagnostics;
using WinSpark.Domain.Entities;
using WinSpark.Domain.Interfaces.AI;
using WinSpark.Domain.Interfaces.Services;
using WinSpark.Domain.Models.AI;
using WinSpark.Domain.Utilities;

namespace WinSpark.AI.Services.Conversation;

public sealed class ConversationIntelligenceWorkflow : IConversationIntelligenceWorkflow
{
    private readonly IConversationContextService _contextService;
    private readonly IConversationAnalysisService _analysisService;
    private readonly IReplyGenerationService _replyService;
    private readonly IConversationMemoryService _memory;
    private readonly IConversationStateService _stateService;
    private readonly IActionExtractionService _actionExtraction;
    private readonly IConversationReplyAnalyticsService _analytics;
    private readonly IAutomationTimelineService _timeline;
    private readonly IAiExecutionTraceService _traceService;
    private readonly IWhatsAppMonitorService _monitorService;
    private readonly IConversationIntelligenceCertificationService _certification;

    private ConversationPromptDebugSnapshot? _lastDebug;

    public ConversationIntelligenceWorkflow(
        IConversationContextService contextService,
        IConversationAnalysisService analysisService,
        IReplyGenerationService replyService,
        IConversationMemoryService memory,
        IConversationStateService stateService,
        IActionExtractionService actionExtraction,
        IConversationReplyAnalyticsService analytics,
        IAutomationTimelineService timeline,
        IAiExecutionTraceService traceService,
        IWhatsAppMonitorService monitorService,
        IConversationIntelligenceCertificationService certification)
    {
        _contextService = contextService;
        _analysisService = analysisService;
        _replyService = replyService;
        _memory = memory;
        _stateService = stateService;
        _actionExtraction = actionExtraction;
        _analytics = analytics;
        _timeline = timeline;
        _traceService = traceService;
        _monitorService = monitorService;
        _certification = certification;
    }

    public ConversationPromptDebugSnapshot? GetLastPromptDebug() => _lastDebug;

    public async Task<ConversationIntelligenceBundle> AnalyzeWhatsAppConversationAsync(string? chatId = null, CancellationToken cancellationToken = default)
    {
        var total = Stopwatch.StartNew();
        var stage = Stopwatch.StartNew();

        WhatsAppMonitorResult? monitorResult = null;
        try
        {
            monitorResult = await _monitorService.DetectAndProcessAsync(chatId, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            // Monitor failure must not block analysis.
        }

        var monitorMs = stage.ElapsedMilliseconds;
        stage.Restart();

        var context = await _contextService.ExtractWhatsAppContextAsync(cancellationToken).ConfigureAwait(false);
        context = MergeMonitorContext(context, monitorResult);
        _memory.RecordMessages(context);

        var contextMs = stage.ElapsedMilliseconds;
        stage.Restart();

        if (string.IsNullOrWhiteSpace(context.LatestMessage))
        {
            var emptyBundle = BuildEmptyContextBundle(context, monitorResult);
            try { _certification.RecordLiveAnalyzeRun(monitorResult, emptyBundle); } catch { }
            return emptyBundle;
        }

        var preliminaryActions = _actionExtraction.ExtractHeuristicActions(context);
        var analysisInput = new ConversationAnalysisInput { Context = context, ActionItems = preliminaryActions };

        // Fast WhatsApp path: one GPT call for the reply only. Heuristics cover analysis/actions/automations.
        var analysis = _analysisService.AnalyzeHeuristically(analysisInput);
        var actions = preliminaryActions;

        var analysisMs = stage.ElapsedMilliseconds;
        stage.Restart();

        var stateUpdate = _stateService.UpdateState(context, analysis, actions, _memory);
        foreach (var evt in stateUpdate.TimelineEvents)
            _ = _timeline.RecordAsync(evt.Stage, evt.Summary, cancellationToken: CancellationToken.None);

        var replyInput = new ConversationReplyInput
        {
            Context = context,
            Analysis = analysis,
            ActionItems = actions,
            State = stateUpdate.State
        };

        var reply = await _replyService.GenerateReplyAsync(replyInput, cancellationToken, maxAttempts: 1).ConfigureAwait(false);
        var replyMs = stage.ElapsedMilliseconds;
        stage.Restart();

        if (string.IsNullOrWhiteSpace(reply.Body))
        {
            var emergencyIntent = ConversationIntentHelper.ClassifyIntent(context.LatestMessage, actions);
            var emergencyBody = ReplyGenerationService.BuildEmergencyReplyForMessage(context.LatestMessage, emergencyIntent);
            reply = new SuggestedReply
            {
                Body = emergencyBody,
                Tone = "Professional",
                Confidence = 0.25,
                Reasoning = "Emergency fallback — GPT unavailable and heuristic reply was empty.",
                Source = AiReplySource.Fallback,
                IsLowQuality = true
            };
        }

        var recentReplies = _memory.GetRecentAiReplies(context.ChatName);
        var intent = ConversationIntentHelper.ClassifyIntent(context.LatestMessage, actions);
        var isDuplicate = recentReplies.Any(r =>
            string.Equals(r.Trim(), reply.Body.Trim(), StringComparison.OrdinalIgnoreCase));

        _memory.RecordContext(context, analysis);
        _memory.RecordPendingActions(context.ChatName, actions);
        _memory.RecordSuggestion(context.ChatName, reply.Body);
        _memory.RecordAiReply(context.ChatName, reply.Body);

        _ = Task.Run(async () =>
        {
            try
            {
                await _analytics.RecordGeneratedAsync(
                    context.ChatName, reply.Body, context.LatestMessage, intent, isDuplicate, CancellationToken.None).ConfigureAwait(false);

                if (isDuplicate)
                    await _analytics.RecordDuplicateAsync(context.ChatName, reply.Body, "Matched recent AI reply", CancellationToken.None).ConfigureAwait(false);
            }
            catch
            {
                // Analytics must not block reply delivery to UI.
            }
        }, CancellationToken.None);

        _lastDebug = BuildDebugSnapshot(analysisInput, replyInput, actions, stateUpdate.State);

        var diagnostics = _traceService.BuildSessionDiagnostics();
        diagnostics = new ConversationAiDiagnostics
        {
            AnalysisDecision = diagnostics.AnalysisDecision,
            ReplyDecision = diagnostics.ReplyDecision,
            ContextValidation = _traceService.ValidateContext(context, stateUpdate.State, actions, _memory.BuildHistoryPrompt(context.ChatName)),
            Analytics = diagnostics.Analytics,
            LastHealthCheck = diagnostics.LastHealthCheck
        };

        var pipelineTrace = BuildPipelineTrace(context, reply, diagnostics, _lastDebug);
        var automationSuggestions = BuildHeuristicAutomationSuggestions(context, analysis, actions);

        var bundle = new ConversationIntelligenceBundle
        {
            Context = context,
            Analysis = analysis,
            Reply = reply,
            Actions = actions,
            AutomationSuggestions = automationSuggestions,
            PromptDebug = _lastDebug,
            State = stateUpdate.State,
            FollowUpSuggestions = stateUpdate.State.FollowUpSuggestions,
            Diagnostics = diagnostics,
            PipelineTrace = pipelineTrace
        };

        try
        {
            _certification.RecordLiveAnalyzeRun(monitorResult, bundle);
        }
        catch
        {
            // Certification recording must not block analysis.
        }

        total.Stop();
        Debug.WriteLine(
            $"[WhatsAppAnalyze] total={total.ElapsedMilliseconds}ms monitor={monitorMs}ms context={contextMs}ms analysis={analysisMs}ms reply={replyMs}ms");

        return bundle;
    }

    private static IReadOnlyList<ConversationAutomationSuggestion> BuildHeuristicAutomationSuggestions(
        IntelligenceConversationContext context,
        ConversationAnalysisResult analysis,
        IReadOnlyList<ExtractedConversationAction> actions)
    {
        var suggestions = new List<ConversationAutomationSuggestion>();
        if (actions.Any(a => a.ActionType == "Invoice"))
        {
            suggestions.Add(new ConversationAutomationSuggestion
            {
                Title = "Invoice request draft",
                Description = "When invoice requests appear → create invoice response draft",
                TriggerHint = "message contains 'invoice'",
                Confidence = 0.65
            });
        }

        if (actions.Any(a => a.ActionType == "Meeting") ||
            context.LatestMessage.Contains("tomorrow", StringComparison.OrdinalIgnoreCase))
        {
            suggestions.Add(new ConversationAutomationSuggestion
            {
                Title = "Meeting reminder",
                Description = "When meeting messages appear → suggest calendar reminder draft",
                TriggerHint = "message contains 'meeting' or 'tomorrow'",
                Confidence = 0.6
            });
        }

        return suggestions;
    }

    private ConversationPromptDebugSnapshot BuildDebugSnapshot(
        ConversationAnalysisInput analysisInput,
        ConversationReplyInput replyInput,
        IReadOnlyList<ExtractedConversationAction> actions,
        ConversationStateSnapshot state)
    {
        var analysisService = _analysisService as ConversationAnalysisService;
        var replyService = _replyService as ReplyGenerationService;
        var memoryService = _memory as ConversationMemoryService;

        var (analysisSystem, analysisUser) = analysisService?.BuildPrompts(analysisInput)
            ?? ConversationPromptBuilder.BuildAnalysisPrompt(analysisInput, _memory.BuildHistoryPrompt(analysisInput.Context.ChatName));
        var (replySystem, replyUser) = replyService?.BuildPrompts(replyInput, 1, null)
            ?? ConversationPromptBuilder.BuildReplyPrompt(
                replyInput,
                _memory.BuildHistoryPrompt(replyInput.Context.ChatName),
                _stateService.BuildStatePrompt(state),
                _memory.GetRecentAiReplies(replyInput.Context.ChatName),
                1,
                null);

        var memorySnapshot = memoryService?.BuildMemorySnapshot(replyInput.Context.ChatName)
            ?? _memory.BuildHistoryPrompt(replyInput.Context.ChatName);

        return ConversationPromptBuilder.BuildDebugSnapshot(
            analysisSystem, analysisUser, replySystem, replyUser,
            replyInput.Context, memorySnapshot, actions,
            _stateService.BuildStatePrompt(state));
    }

    private static AnalyzePipelineTrace BuildPipelineTrace(
        IntelligenceConversationContext context,
        SuggestedReply reply,
        ConversationAiDiagnostics diagnostics,
        ConversationPromptDebugSnapshot? promptDebug)
    {
        var decision = diagnostics.ReplyDecision;
        var raw = reply.RawGptResponse ?? decision.RawGptResponse ?? string.Empty;
        var trace = new AnalyzePipelineTrace
        {
            Parse = "PASS",
            Context = string.IsNullOrWhiteSpace(context.LatestMessage) ? "FAIL" : "PASS",
            LatestMessage = context.LatestMessage,
            MessageCount = context.PreviousMessages.Count + (string.IsNullOrWhiteSpace(context.LatestMessage) ? 0 : 1),
            HistoryCount = context.PreviousMessages.Count,
            PromptLength = promptDebug?.ReplyUserPrompt?.Length ?? promptDebug?.TotalPromptChars ?? decision.PromptTokens,
            RequestSent = decision.GptRequestSent,
            ResponseLength = raw.Length,
            ResponsePreview = raw.Length == 0 ? string.Empty : raw[..Math.Min(200, raw.Length)],
            GptRequest = decision.GptRequestSent ? "PASS" : "FAIL",
            GptResponse = decision.GptResponseReceived ? "PASS" : "FAIL",
            ReplyValidation = ReplyGenerationService.ValidateReplyBody(reply.Body).Ok ? "PASS" : "FAIL",
            FailureReason = string.IsNullOrWhiteSpace(reply.Body) ? reply.Reasoning : string.Empty
        };

        if (!decision.GptRequestSent)
            trace.FailureReason = decision.FailureReason ?? "GptRequestFailed";
        else if (!decision.GptResponseReceived)
            trace.FailureReason = "GptResponseEmpty";
        else if (string.IsNullOrWhiteSpace(reply.Body))
            trace.FailureReason = string.IsNullOrWhiteSpace(reply.Reasoning) ? "ReplyRejected" : reply.Reasoning;

        return trace;
    }

    private static string TruncateMessage(string? text, int max) =>
        string.IsNullOrEmpty(text) ? string.Empty : text.Length <= max ? text : text[..max] + "…";

    private ConversationIntelligenceBundle BuildEmptyContextBundle(
        IntelligenceConversationContext context,
        WhatsAppMonitorResult? monitorResult)
    {
        var analysis = new ConversationAnalysisResult
        {
            Intent = "Information",
            Topic = "General",
            Sentiment = "Neutral",
            Priority = "Low",
            Summary = context.Summary,
            Confidence = 0.5
        };

        return new ConversationIntelligenceBundle
        {
            Context = context,
            Analysis = analysis,
            Reply = new SuggestedReply
            {
                Body = string.Empty,
                Reasoning = "ContextEmpty — LatestMessageEmpty",
                Source = AiReplySource.Fallback,
                IsLowQuality = true
            },
            State = new ConversationStateSnapshot { ChatName = context.ChatName, ActiveTopic = monitorResult?.ActiveTopic ?? "General" },
            Diagnostics = _traceService.BuildSessionDiagnostics(),
            PipelineTrace = new AnalyzePipelineTrace
            {
                Parse = "FAIL",
                Context = "FAIL",
                GptRequest = "SKIPPED",
                GptResponse = "SKIPPED",
                ReplyValidation = "SKIPPED",
                UiAssignment = "SKIPPED",
                FailureReason = "LatestMessageEmpty",
                LatestMessage = context.LatestMessage,
                HistoryCount = context.PreviousMessages.Count
            }
        };
    }

    private static IntelligenceConversationContext MergeMonitorContext(
        IntelligenceConversationContext context,
        WhatsAppMonitorResult? monitor)
    {
        if (monitor is null || monitor.Messages.Count == 0)
            return context;

        var monitorTexts = monitor.Messages.Select(m => m.Text).ToList();
        var contactLatest = monitor.LatestContactMessage?.Text
            ?? monitor.Messages.LastOrDefault(m => m.Sender == MessageSender.Contact)?.Text
            ?? monitorTexts.LastOrDefault()
            ?? context.LatestMessage;

        if (!string.IsNullOrWhiteSpace(context.LatestMessage) &&
            !WhatsAppOcrQualityHelper.IsGarbageMessage(context.LatestMessage))
            contactLatest = context.LatestMessage;

        var chatName = string.IsNullOrWhiteSpace(monitor.ChatId) ? context.ChatName : monitor.ChatId;
        var previous = monitorTexts.Count > 1 ? monitorTexts.Take(monitorTexts.Count - 1).ToList() : context.PreviousMessages;

        return new IntelligenceConversationContext
        {
            ChatName = chatName,
            Participants = string.IsNullOrWhiteSpace(chatName) ? context.Participants : [chatName],
            LatestMessage = contactLatest,
            LatestSender = chatName,
            PreviousMessages = previous,
            Summary = $"Chat '{chatName}' — latest: {contactLatest}",
            Confidence = Math.Max(context.Confidence, 0.8),
            CapturedAtUtc = DateTime.UtcNow
        };
    }
}
