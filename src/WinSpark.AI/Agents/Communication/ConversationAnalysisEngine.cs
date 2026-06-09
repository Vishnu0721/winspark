using System.Text.Json;
using WinSpark.Domain.Interfaces.Agents;
using WinSpark.Domain.Interfaces.Repositories;
using WinSpark.Domain.Models.Communication;

namespace WinSpark.AI.Agents.Communication;

public sealed class ConversationAnalysisEngine : IConversationAnalysisEngine
{
    private readonly IConversationSummaryRepository _summaryRepository;

    public ConversationAnalysisEngine(IConversationSummaryRepository summaryRepository) =>
        _summaryRepository = summaryRepository;

    public async Task<ConversationSummary> AnalyzeConversationAsync(
        ConversationContext context,
        IReadOnlyList<MessageContext> messages,
        CancellationToken cancellationToken = default)
    {
        var conversationMessages = messages.Where(m => m.ConversationId == context.ContextId).ToList();
        var priorityScore = ComputePriorityScore(context, conversationMessages);
        var actionItems = ExtractActionItems(context, conversationMessages);
        var followUps = ExtractFollowUps(context, conversationMessages);
        var risks = DetectRisks(context, conversationMessages);

        var summary = new ConversationSummary
        {
            AgentId = context.AgentId,
            ConversationTitle = context.ConversationTitle,
            Platform = context.Platform,
            Summary = BuildSummaryText(context, conversationMessages, actionItems, risks),
            PriorityScore = priorityScore,
            ActionItems = actionItems,
            FollowUps = followUps,
            Risks = risks
        };

        await _summaryRepository.InsertAsync(new Domain.Entities.ConversationSummaryEntity
        {
            SummaryId = summary.SummaryId,
            AgentId = summary.AgentId,
            ConversationTitle = summary.ConversationTitle,
            Platform = summary.Platform,
            Summary = summary.Summary,
            PriorityScore = summary.PriorityScore,
            ActionItemsJson = JsonSerializer.Serialize(summary.ActionItems),
            FollowUpsJson = JsonSerializer.Serialize(summary.FollowUps),
            RisksJson = JsonSerializer.Serialize(summary.Risks),
            GeneratedAtUtc = summary.GeneratedAtUtc
        }, cancellationToken).ConfigureAwait(false);

        return summary;
    }

    public async Task<IReadOnlyList<ConversationSummary>> AnalyzeAllAsync(
        IReadOnlyList<ConversationContext> contexts,
        IReadOnlyList<MessageContext> messages,
        CancellationToken cancellationToken = default)
    {
        var summaries = new List<ConversationSummary>();
        foreach (var context in contexts)
        {
            summaries.Add(await AnalyzeConversationAsync(context, messages, cancellationToken).ConfigureAwait(false));
        }

        return summaries;
    }

    private static double ComputePriorityScore(ConversationContext context, IReadOnlyList<MessageContext> messages)
    {
        var score = context.UnreadCount * 0.08;
        score += messages.Count(m => m.IsMention) * 0.25;
        score += messages.Count(m => m.IsHighPriority) * 0.3;
        if (context.ConversationType is "meeting") score += 0.2;
        return Math.Min(1.0, score);
    }

    private static List<string> ExtractActionItems(ConversationContext context, IReadOnlyList<MessageContext> messages)
    {
        var items = new List<string>();
        if (messages.Any(m => m.IsMention))
            items.Add($"Respond to mention in {context.ConversationTitle}");
        if (context.UnreadCount > 0)
            items.Add($"Review {context.UnreadCount} unread message(s) in {context.ConversationTitle}");
        if (messages.Any(m => m.IsHighPriority))
            items.Add("Address high-priority message");
        return items;
    }

    private static List<string> ExtractFollowUps(ConversationContext context, IReadOnlyList<MessageContext> messages)
    {
        var followUps = new List<string>();
        if (context.ConversationType is "email" or "thread")
            followUps.Add($"Follow up on {context.ConversationTitle}");
        if (context.ConversationType == "meeting")
            followUps.Add("Send meeting notes and action items to participants");
        return followUps;
    }

    private static List<string> DetectRisks(ConversationContext context, IReadOnlyList<MessageContext> messages)
    {
        var risks = new List<string>();
        if (context.UnreadCount > 10)
            risks.Add("Message backlog may cause missed deadlines");
        if (messages.Any(m => m.IsHighPriority) && context.UnreadCount > 3)
            risks.Add("High-priority messages buried in unread queue");
        if (context.ConversationType == "meeting" && !context.IsActive)
            risks.Add("Meeting may have ended without follow-up");
        return risks;
    }

    private static string BuildSummaryText(ConversationContext context, IReadOnlyList<MessageContext> messages, List<string> actionItems, List<string> risks)
    {
        var parts = new List<string> { context.Summary };
        if (messages.Count > 0)
            parts.Add($"{messages.Count} message(s) analyzed.");
        if (actionItems.Count > 0)
            parts.Add($"{actionItems.Count} action item(s) identified.");
        if (risks.Count > 0)
            parts.Add($"{risks.Count} risk(s) detected.");
        return string.Join(" ", parts);
    }
}
