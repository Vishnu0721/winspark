using WinSpark.Domain.Interfaces.Agents;
using WinSpark.Domain.Interfaces.Repositories;
using WinSpark.Domain.Models.Communication;

namespace WinSpark.AI.Agents.Communication;

public sealed class MeetingAnalysisEngine : IMeetingAnalysisEngine
{
    private readonly IMeetingInsightRepository _insightRepository;

    public MeetingAnalysisEngine(IMeetingInsightRepository insightRepository) =>
        _insightRepository = insightRepository;

    public async Task<IReadOnlyList<MeetingInsight>> AnalyzeMeetingsAsync(
        IReadOnlyList<ConversationContext> contexts,
        IReadOnlyList<MessageContext> messages,
        CancellationToken cancellationToken = default)
    {
        var insights = new List<MeetingInsight>();

        foreach (var context in contexts)
        {
            if (context.ConversationType == "meeting" && context.IsActive)
            {
                var insight = new MeetingInsight
                {
                    AgentId = context.AgentId,
                    Title = context.ConversationTitle,
                    Platform = context.Platform,
                    Status = "InProgress",
                    InsightType = "Upcoming",
                    Description = $"Active meeting detected: {context.ConversationTitle}",
                    Confidence = 0.85
                };
                insights.Add(insight);
                await PersistInsightAsync(insight, cancellationToken).ConfigureAwait(false);
            }

            if (CommunicationWindowParser.IsMeetingRelated(context.WindowTitle) && !context.IsActive)
            {
                var insight = new MeetingInsight
                {
                    AgentId = context.AgentId,
                    Title = context.ConversationTitle,
                    Platform = context.Platform,
                    Status = "Ended",
                    InsightType = "Missed",
                    Description = $"Meeting window closed without active follow-up: {context.ConversationTitle}",
                    Confidence = 0.6
                };
                insights.Add(insight);
                await PersistInsightAsync(insight, cancellationToken).ConfigureAwait(false);
            }
        }

        insights.AddRange(DetectMeetingPatterns(contexts));
        insights.AddRange(GenerateRecommendations(contexts, messages));

        foreach (var pattern in insights.Where(i => i.InsightType is "Pattern" or "Recommendation"))
            await PersistInsightAsync(pattern, cancellationToken).ConfigureAwait(false);

        return insights;
    }

    private static List<MeetingInsight> DetectMeetingPatterns(IReadOnlyList<ConversationContext> contexts)
    {
        var meetingContexts = contexts.Where(c => c.ConversationType == "meeting").ToList();
        if (meetingContexts.Count < 2)
            return [];

        return
        [
            new MeetingInsight
            {
                AgentId = meetingContexts[0].AgentId,
                Title = "Recurring meeting pattern",
                Platform = meetingContexts[0].Platform,
                InsightType = "Pattern",
                Description = $"Detected {meetingContexts.Count} meeting-related contexts. Consider blocking focus time between meetings.",
                Confidence = 0.7
            }
        ];
    }

    private static List<MeetingInsight> GenerateRecommendations(IReadOnlyList<ConversationContext> contexts, IReadOnlyList<MessageContext> messages)
    {
        var recommendations = new List<MeetingInsight>();
        var activeMeetings = contexts.Count(c => c.ConversationType == "meeting" && c.IsActive);

        if (activeMeetings > 0)
        {
            recommendations.Add(new MeetingInsight
            {
                AgentId = contexts.First(c => c.ConversationType == "meeting").AgentId,
                Title = "Prepare meeting notes",
                Platform = "Cross-platform",
                InsightType = "Recommendation",
                Description = "An active meeting is detected. Capture key decisions and action items.",
                Confidence = 0.8
            });
        }

        if (messages.Any(m => m.IsHighPriority) && activeMeetings > 0)
        {
            recommendations.Add(new MeetingInsight
            {
                AgentId = contexts.First().AgentId,
                Title = "Defer non-urgent items during meeting",
                Platform = "Cross-platform",
                InsightType = "Recommendation",
                Description = "High-priority messages exist while a meeting is active. Review after the meeting.",
                Confidence = 0.75
            });
        }

        return recommendations;
    }

    private async Task PersistInsightAsync(MeetingInsight insight, CancellationToken cancellationToken)
    {
        await _insightRepository.InsertAsync(new Domain.Entities.MeetingInsightEntity
        {
            InsightId = insight.InsightId,
            AgentId = insight.AgentId,
            Title = insight.Title,
            Platform = insight.Platform,
            ScheduledAtUtc = insight.ScheduledAtUtc,
            Status = insight.Status,
            InsightType = insight.InsightType,
            Description = insight.Description,
            Confidence = insight.Confidence,
            GeneratedAtUtc = insight.GeneratedAtUtc
        }, cancellationToken).ConfigureAwait(false);
    }
}
