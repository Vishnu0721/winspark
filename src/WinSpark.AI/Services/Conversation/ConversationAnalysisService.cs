using System.Text.Json;
using WinSpark.Domain.Entities;
using WinSpark.Domain.Interfaces.AI;
using WinSpark.Domain.Interfaces.Repositories;
using WinSpark.Domain.Models.AI;
using WinSpark.Domain.Utilities;

namespace WinSpark.AI.Services.Conversation;

public sealed class ConversationAnalysisService : IConversationAnalysisService
{
    private readonly IConversationMemoryService _memory;
    private readonly IAiExecutionTraceService _traceService;

    public ConversationAnalysisService(
        IConversationMemoryService memory,
        IAiExecutionTraceService traceService)
    {
        _memory = memory;
        _traceService = traceService;
    }

    public (string System, string User) BuildPrompts(ConversationAnalysisInput input)
    {
        var memory = _memory.BuildHistoryPrompt(input.Context.ChatName);
        return ConversationPromptBuilder.BuildAnalysisPrompt(input, memory);
    }

    public async Task<ConversationAnalysisResult> AnalyzeAsync(
        ConversationAnalysisInput input,
        CancellationToken cancellationToken = default)
    {
        var context = input.Context;
        var fallback = HeuristicAnalysis(context, input.ActionItems);
        var (system, user) = BuildPrompts(input);
        var memorySnapshot = _memory.BuildHistoryPrompt(context.ChatName);
        var history = ConversationPromptBuilder.FormatMessages(context);
        var validation = _traceService.ValidateContext(context, null, input.ActionItems, memorySnapshot);

        var call = await _traceService.ExecuteAsync(new AiConversationGptRequest
        {
            OperationType = AiExecutionOperationType.Analysis,
            ChatName = context.ChatName,
            SystemPrompt = system,
            UserPrompt = user,
            ConversationHistory = history,
            ChatThread = WhatsAppThreadHelper.ToChatMessages(context.WhatsAppThread),
            MemorySnapshot = memorySnapshot,
            Topic = input.ActionItems.FirstOrDefault()?.ActionType,
            ActionItemsJson = JsonSerializer.Serialize(input.ActionItems),
            ContextValidation = validation,
            MaxTokens = 600
        }, cancellationToken).ConfigureAwait(false);

        var root = ConversationGptHelper.TryParseObject(call.Content);
        if (root is null)
        {
            var reason = call.Success ? "Invalid JSON response from GPT" : call.FailureReason ?? "GPT call failed";
            await _traceService.RecordDecisionAsync(new AiReplyDecision
            {
                TraceId = call.TraceId,
                OperationType = AiExecutionOperationType.Analysis,
                ReplySource = AiReplySource.Heuristic,
                FailureReason = reason,
                SelectionReason = $"Fallback selected: {reason}",
                ProcessedResponse = JsonSerializer.Serialize(fallback),
                RawGptResponse = call.RawContent,
                ProviderUsed = call.ProviderUsed,
                ModelUsed = call.ModelUsed,
                PromptTokens = call.PromptTokens,
                ResponseTokens = call.ResponseTokens,
                DurationMs = call.DurationMs,
                ContextValidation = validation
            }, cancellationToken).ConfigureAwait(false);
            return fallback;
        }

        var el = root.Value;
        var intent = el.TryGetProperty("intent", out var i) ? i.GetString() ?? fallback.Intent : fallback.Intent;
        if (string.IsNullOrWhiteSpace(intent) || intent.Equals("Information", StringComparison.OrdinalIgnoreCase))
            intent = ConversationIntentHelper.ClassifyIntent(context.LatestMessage, input.ActionItems);

        var result = new ConversationAnalysisResult
        {
            Intent = intent,
            Topic = el.TryGetProperty("topic", out var t) ? t.GetString() ?? fallback.Topic : fallback.Topic,
            Sentiment = el.TryGetProperty("sentiment", out var s) ? s.GetString() ?? fallback.Sentiment : fallback.Sentiment,
            Priority = el.TryGetProperty("priority", out var p) ? p.GetString() ?? fallback.Priority : fallback.Priority,
            ActionRequired = el.TryGetProperty("actionRequired", out var a)
                ? ConversationGptHelper.ReadBoolean(a, fallback.ActionRequired)
                : fallback.ActionRequired,
            Confidence = el.TryGetProperty("confidence", out var c)
                ? ConversationGptHelper.ReadDouble(c, fallback.Confidence)
                : fallback.Confidence,
            Summary = el.TryGetProperty("summary", out var sm) ? sm.GetString() ?? fallback.Summary : fallback.Summary
        };

        await _traceService.RecordDecisionAsync(new AiReplyDecision
        {
            TraceId = call.TraceId,
            OperationType = AiExecutionOperationType.Analysis,
            ReplySource = AiReplySource.GPT55,
            SelectionReason = $"Provider: {call.ProviderUsed} | Topic: {result.Topic} | Intent: {result.Intent}",
            ProcessedResponse = JsonSerializer.Serialize(result),
            RawGptResponse = call.RawContent,
            ProviderUsed = call.ProviderUsed,
            ModelUsed = call.ModelUsed,
            PromptTokens = call.PromptTokens,
            ResponseTokens = call.ResponseTokens,
            DurationMs = call.DurationMs,
            ContextValidation = validation
        }, cancellationToken).ConfigureAwait(false);

        return result;
    }

    public ConversationAnalysisResult AnalyzeHeuristically(ConversationAnalysisInput input) =>
        HeuristicAnalysis(input.Context, input.ActionItems);

    private static ConversationAnalysisResult HeuristicAnalysis(
        IntelligenceConversationContext context,
        IReadOnlyList<ExtractedConversationAction> actions)
    {
        var intent = ConversationIntentHelper.ClassifyIntent(context.LatestMessage, actions);
        var actionRequired = intent is "Question" or "Meeting" or "Invoice" or "Task" or "Request";

        return new ConversationAnalysisResult
        {
            Intent = intent,
            Topic = ExtractTopic(context.LatestMessage, actions),
            Sentiment = "Neutral",
            Priority = actionRequired ? "Medium" : "Low",
            ActionRequired = actionRequired,
            Confidence = 0.5,
            Summary = context.Summary
        };
    }

    private static string ExtractTopic(string message, IReadOnlyList<ExtractedConversationAction> actions)
    {
        if (actions.Count > 0 && !string.IsNullOrWhiteSpace(actions[0].Task))
            return actions[0].Task;

        return message.Length > 60 ? message[..60] : message;
    }
}
