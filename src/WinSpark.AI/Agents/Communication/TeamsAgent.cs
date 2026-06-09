using WinSpark.Domain.Constants;
using WinSpark.Domain.Interfaces.AI;
using WinSpark.Domain.Interfaces.Engines;
using WinSpark.Domain.Models.Agents;
using WinSpark.Domain.Models.AI;
using WinSpark.Domain.Models.Automation;
using WinSpark.Domain.Models.Communication;

namespace WinSpark.AI.Agents.Communication;

public sealed class TeamsAgent : CommunicationAgentBase
{
    public const string Id = "teams-agent";

    private readonly IWindowDiscoveryEngine _discoveryEngine;

    public TeamsAgent(IWindowDiscoveryEngine discoveryEngine, IAISafetyService safetyService) : base(safetyService)
    {
        _discoveryEngine = discoveryEngine;
    }

    public override string AgentId => Id;
    public override string DisplayName => "Microsoft Teams Agent";
    public override string Description => "Chat context, meetings, notifications, mentions, and conversation summaries for Microsoft Teams.";
    public override string Version => "1.0.0";
    public override string Platform => "Teams";

    public override AgentCapabilities Capabilities => new()
    {
        Flags = AgentCapabilityFlags.ApplicationDetection | AgentCapabilityFlags.ContextExtraction |
                AgentCapabilityFlags.Recommendations | AgentCapabilityFlags.SuggestedAutomations |
                AgentCapabilityFlags.MessageAwareness | AgentCapabilityFlags.MeetingAwareness |
                AgentCapabilityFlags.ConversationAnalysis | AgentCapabilityFlags.DraftResponses,
        Features = ["Chat Context", "Meetings", "Notifications", "Mentions",
                    "Conversation Summaries", "Action Suggestions"]
    };

    public override IReadOnlyList<string> SupportedProcessNames { get; } = ["Teams", "ms-teams"];

    public override async Task<ConversationContext> ExtractConversationContextAsync(CancellationToken cancellationToken = default)
    {
        var snapshot = _discoveryEngine.CurrentSnapshot;
        var window = snapshot?.Windows is not null
            ? CommunicationWindowParser.FindActiveWindow(snapshot.Windows, SupportsProcess)
            : null;

        if (window is null)
        {
            return new ConversationContext
            {
                AgentId = AgentId,
                Platform = Platform,
                ProcessName = "Teams",
                Summary = "Microsoft Teams is not currently open.",
                ConversationType = "chat"
            };
        }

        var unread = CommunicationWindowParser.ExtractUnreadCount(window.Title);
        var conversationTitle = CommunicationWindowParser.ExtractConversationTitle(window.Title, "| Microsoft Teams");
        var isMeeting = CommunicationWindowParser.IsMeetingRelated(window.Title) ||
                        window.Title.Contains("Call", StringComparison.OrdinalIgnoreCase);
        var hasMention = CommunicationWindowParser.ContainsMention(window.Title);

        await LogAuditAsync("context.extracted", $"Window: {window.Title}", cancellationToken).ConfigureAwait(false);

        return new ConversationContext
        {
            AgentId = AgentId,
            Platform = Platform,
            ProcessName = window.ProcessName,
            WindowTitle = window.Title,
            ConversationTitle = conversationTitle,
            ConversationType = isMeeting ? "meeting" : "chat",
            IsActive = window.IsActive,
            UnreadCount = unread,
            Properties = new Dictionary<string, string>
            {
                ["hasMention"] = hasMention.ToString(),
                ["isMeeting"] = isMeeting.ToString(),
                ["channel"] = window.Title.Contains("General", StringComparison.OrdinalIgnoreCase) ? "channel" : "chat"
            },
            Summary = isMeeting
                ? $"Teams meeting active: {conversationTitle}"
                : $"Teams chat: {conversationTitle}. {unread} unread."
        };
    }

    public override async Task<IReadOnlyList<MessageContext>> ExtractMessagesAsync(CancellationToken cancellationToken = default)
    {
        var context = await ExtractConversationContextAsync(cancellationToken).ConfigureAwait(false);
        var messages = new List<MessageContext>();

        if (context.Properties.TryGetValue("hasMention", out var mention) && bool.Parse(mention))
        {
            messages.Add(new MessageContext
            {
                ConversationId = context.ContextId,
                Sender = "Teams",
                Subject = "Mention",
                Preview = $"You were mentioned in {context.ConversationTitle}",
                Channel = context.Properties.GetValueOrDefault("channel", "chat"),
                IsMention = true,
                IsUnread = true
            });
        }

        if (context.UnreadCount > 0)
        {
            messages.Add(new MessageContext
            {
                ConversationId = context.ContextId,
                Sender = context.ConversationTitle,
                Preview = $"{context.UnreadCount} unread message(s)",
                Channel = context.Properties.GetValueOrDefault("channel", "chat"),
                IsUnread = true
            });
        }

        return messages;
    }

    public override async Task<CommunicationInsights> GetInsightsAsync(CancellationToken cancellationToken = default)
    {
        var context = await ExtractConversationContextAsync(cancellationToken).ConfigureAwait(false);
        var messages = await ExtractMessagesAsync(cancellationToken).ConfigureAwait(false);

        var highlights = new List<string>();
        if (messages.Any(m => m.IsMention)) highlights.Add("You have mentions");
        if (context.UnreadCount > 0) highlights.Add($"{context.UnreadCount} unread messages");
        if (context.ConversationType == "meeting") highlights.Add("Active meeting");

        return new CommunicationInsights
        {
            AgentId = AgentId,
            UnreadMessageCount = context.UnreadCount,
            MentionCount = messages.Count(m => m.IsMention),
            UpcomingMeetingCount = context.ConversationType == "meeting" ? 1 : 0,
            PriorityScore = Math.Min(1.0, context.UnreadCount * 0.08 + messages.Count(m => m.IsMention) * 0.25),
            Highlights = highlights
        };
    }

    public override async Task<IReadOnlyList<CommunicationRecommendation>> GetCommunicationRecommendationsAsync(CancellationToken cancellationToken = default)
    {
        var context = await ExtractConversationContextAsync(cancellationToken).ConfigureAwait(false);
        var messages = await ExtractMessagesAsync(cancellationToken).ConfigureAwait(false);
        var recommendations = new List<CommunicationRecommendation>();

        if (messages.Any(m => m.IsMention))
        {
            recommendations.Add(CreateRecommendation(AgentId, "Mention",
                "Teams mention detected",
                $"You were mentioned in '{context.ConversationTitle}'. Review and respond when ready.",
                0.9));
        }

        if (context.ConversationType == "meeting")
        {
            recommendations.Add(CreateRecommendation(AgentId, "Meeting",
                "Teams meeting in progress",
                "A Teams meeting is active. Ensure notes are captured and action items recorded.",
                0.75));
        }

        if (context.UnreadCount > 3)
        {
            recommendations.Add(CreateRecommendation(AgentId, "Chat",
                "Unread Teams messages",
                $"{context.UnreadCount} unread messages in Teams chats.",
                0.7));
        }

        return recommendations;
    }

    public override async Task<IReadOnlyList<DraftResponse>> GetDraftResponsesAsync(CancellationToken cancellationToken = default)
    {
        var context = await ExtractConversationContextAsync(cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrEmpty(context.ConversationTitle))
            return [];

        return
        [
            CreateDraftResponse(AgentId, context.ConversationTitle,
                string.Empty,
                $"Thanks for the update. I'll review and get back to you on {context.ConversationTitle}.",
                "Collaborative")
        ];
    }

    public override Task<IReadOnlyList<DraftAutomationRule>> GetSuggestedAutomationsAsync(CancellationToken cancellationToken = default)
    {
        return Task.FromResult<IReadOnlyList<DraftAutomationRule>>([
            new()
            {
                Name = "Notify on Teams mention",
                Description = "Draft: Alert when Teams window title indicates a mention (requires approval)",
                Trigger = new AutomationTriggerDefinition
                {
                    TypeId = AutomationTypeIds.TriggerWindowTitleChanged,
                    Parameters = new() { ["processName"] = "Teams" }
                },
                Actions =
                [
                    new AutomationActionDefinition
                    {
                        TypeId = AutomationTypeIds.ActionShowNotification,
                        Parameters = new() { ["message"] = "Teams mention detected — review when ready" }
                    }
                ]
            }
        ]);
    }
}
