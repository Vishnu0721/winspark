using System.Text.Json;
using WinSpark.Domain.Interfaces.AI;
using WinSpark.Domain.Interfaces.Repositories;
using WinSpark.Domain.Models.AI;

namespace WinSpark.AI.Services.Conversation;

public sealed class ActionExtractionService : IActionExtractionService
{
    private readonly IAIGateway _gateway;
    private readonly ISettingsRepository _settings;

    public ActionExtractionService(IAIGateway gateway, ISettingsRepository settings)
    {
        _gateway = gateway;
        _settings = settings;
    }

    public IReadOnlyList<ExtractedConversationAction> ExtractHeuristicActions(IntelligenceConversationContext context) =>
        HeuristicActions(context);

    public async Task<IReadOnlyList<ExtractedConversationAction>> ExtractActionsAsync(
        IntelligenceConversationContext context,
        ConversationAnalysisResult analysis,
        CancellationToken cancellationToken = default)
    {
        var heuristic = HeuristicActions(context);
        if (!_gateway.IsEnabled)
            return heuristic;

        var messages = ConversationPromptBuilder.FormatMessages(context);
        var prompt =
            "Extract actionable items from this message. Return JSON array with objects: task, deadline, actionType (Task|Meeting|Invoice|FollowUp), confidence.\n\n" +
            $"Chat: {context.ChatName}\n" +
            $"Latest message: {context.LatestMessage}\n" +
            $"Recent messages:\n{messages}\n" +
            $"Intent: {analysis.Intent}\n" +
            $"Topic: {analysis.Topic}";

        var json = await ConversationGptHelper.CompleteJsonAsync(
            _gateway, _settings,
            "Extract tasks from messages. JSON array only.",
            prompt, 400, cancellationToken).ConfigureAwait(false);

        if (string.IsNullOrWhiteSpace(json))
            return heuristic;

        try
        {
            using var doc = JsonDocument.Parse(ConversationGptHelper.ExtractJsonArray(json));
            var items = doc.RootElement.EnumerateArray().Select(el => new ExtractedConversationAction
            {
                Task = el.TryGetProperty("task", out var t) ? t.GetString() ?? string.Empty : string.Empty,
                Deadline = el.TryGetProperty("deadline", out var d) ? d.GetString() : null,
                ActionType = el.TryGetProperty("actionType", out var a) ? a.GetString() ?? "Task" : "Task",
                Confidence = el.TryGetProperty("confidence", out var c) ? c.GetDouble() : 0.6
            }).Where(a => !string.IsNullOrWhiteSpace(a.Task)).ToList();

            return items.Count > 0 ? items : heuristic;
        }
        catch
        {
            return heuristic;
        }
    }

    public async Task<IReadOnlyList<ConversationAutomationSuggestion>> SuggestAutomationsAsync(
        IntelligenceConversationContext context,
        ConversationAnalysisResult analysis,
        IReadOnlyList<ExtractedConversationAction> actions,
        CancellationToken cancellationToken = default)
    {
        var suggestions = HeuristicAutomations(context, analysis, actions);
        if (!_gateway.IsEnabled)
            return suggestions;

        var prompt =
            "Suggest safe user-approved automation rules (draft only, never auto-send). Return JSON array with objects: title, description, triggerHint, confidence.\n\n" +
            $"Chat: {context.ChatName}\n" +
            $"Latest: {context.LatestMessage}\n" +
            $"Intent: {analysis.Intent}\n" +
            $"Actions: {string.Join("; ", actions.Select(a => a.Task))}";

        var json = await ConversationGptHelper.CompleteJsonAsync(
            _gateway, _settings,
            "Suggest draft automations requiring user approval. JSON array only. Never auto-send messages.",
            prompt, 500, cancellationToken).ConfigureAwait(false);

        if (string.IsNullOrWhiteSpace(json))
            return suggestions;

        try
        {
            using var doc = JsonDocument.Parse(ConversationGptHelper.ExtractJsonArray(json));
            var items = doc.RootElement.EnumerateArray().Select(el => new ConversationAutomationSuggestion
            {
                Title = el.TryGetProperty("title", out var t) ? t.GetString() ?? string.Empty : string.Empty,
                Description = el.TryGetProperty("description", out var d) ? d.GetString() ?? string.Empty : string.Empty,
                TriggerHint = el.TryGetProperty("triggerHint", out var h) ? h.GetString() ?? string.Empty : string.Empty,
                Confidence = el.TryGetProperty("confidence", out var c) ? c.GetDouble() : 0.5
            }).Where(s => !string.IsNullOrWhiteSpace(s.Title)).ToList();

            return items.Count > 0 ? items : suggestions;
        }
        catch
        {
            return suggestions;
        }
    }

    private static List<ExtractedConversationAction> HeuristicActions(IntelligenceConversationContext context)
    {
        var msg = context.LatestMessage;
        if (string.IsNullOrWhiteSpace(msg))
            return [];

        var actions = new List<ExtractedConversationAction>();
        if (msg.Contains("invoice", StringComparison.OrdinalIgnoreCase))
            actions.Add(new ExtractedConversationAction { Task = "Send invoice", ActionType = "Invoice", Confidence = 0.6 });
        if (msg.Contains("meeting", StringComparison.OrdinalIgnoreCase))
            actions.Add(new ExtractedConversationAction { Task = "Confirm meeting", ActionType = "Meeting", Confidence = 0.6 });

        var byIdx = msg.IndexOf("by ", StringComparison.OrdinalIgnoreCase);
        if (byIdx >= 0)
        {
            var deadline = msg[(byIdx + 3)..].Trim().TrimEnd('.', '!', '?');
            actions.Add(new ExtractedConversationAction
            {
                Task = msg,
                Deadline = deadline.Length < 40 ? deadline : deadline[..40],
                ActionType = "Task",
                Confidence = 0.5
            });
        }

        return actions;
    }

    private static List<ConversationAutomationSuggestion> HeuristicAutomations(
        IntelligenceConversationContext context,
        ConversationAnalysisResult analysis,
        IReadOnlyList<ExtractedConversationAction> actions)
    {
        var list = new List<ConversationAutomationSuggestion>();
        if (actions.Any(a => a.ActionType == "Invoice"))
        {
            list.Add(new ConversationAutomationSuggestion
            {
                Title = "Invoice request draft",
                Description = "When invoice requests appear → create invoice response draft",
                TriggerHint = "message contains 'invoice'",
                Confidence = 0.65
            });
        }
        if (actions.Any(a => a.ActionType == "Meeting") || context.LatestMessage.Contains("tomorrow", StringComparison.OrdinalIgnoreCase))
        {
            list.Add(new ConversationAutomationSuggestion
            {
                Title = "Meeting reminder",
                Description = "When meeting messages appear → suggest calendar reminder draft",
                TriggerHint = "message contains 'meeting' or 'tomorrow'",
                Confidence = 0.6
            });
        }
        return list;
    }
}
