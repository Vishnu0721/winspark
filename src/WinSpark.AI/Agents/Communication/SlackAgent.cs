using WinSpark.Domain.Constants;
using WinSpark.Domain.Interfaces.AI;
using WinSpark.Domain.Interfaces.Engines;
using WinSpark.Domain.Models.Agents;
using WinSpark.Domain.Models.AI;
using WinSpark.Domain.Models.Automation;
using WinSpark.Domain.Models.Communication;

namespace WinSpark.AI.Agents.Communication;

public sealed class SlackAgent : CommunicationAgentBase
{
    public const string Id = "slack-agent";

    private readonly IWindowDiscoveryEngine _discoveryEngine;

    public SlackAgent(IWindowDiscoveryEngine discoveryEngine, IAISafetyService safetyService) : base(safetyService)
    {
        _discoveryEngine = discoveryEngine;
    }

    public override string AgentId => Id;
    public override string DisplayName => "Slack Agent";
    public override string Description => "Channel awareness, mentions, threads, summaries, and recommendations for Slack.";
    public override string Version => "1.0.0";
    public override string Platform => "Slack";

    public override AgentCapabilities Capabilities => new()
    {
        Flags = AgentCapabilityFlags.ApplicationDetection | AgentCapabilityFlags.ContextExtraction |
                AgentCapabilityFlags.Recommendations | AgentCapabilityFlags.SuggestedAutomations |
                AgentCapabilityFlags.MessageAwareness | AgentCapabilityFlags.ConversationAnalysis |
                AgentCapabilityFlags.DraftResponses,
        Features = ["Channels", "Mentions", "Threads", "Summaries", "Recommendations"]
    };

    public override IReadOnlyList<string> SupportedProcessNames { get; } = ["slack"];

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
                ProcessName = "slack",
                Summary = "Slack is not currently open.",
                ConversationType = "channel"
            };
        }

        var unread = CommunicationWindowParser.ExtractUnreadCount(window.Title);
        var conversationTitle = CommunicationWindowParser.ExtractConversationTitle(window.Title, "- Slack");
        var isThread = window.Title.Contains("thread", StringComparison.OrdinalIgnoreCase);
        var hasMention = CommunicationWindowParser.ContainsMention(window.Title);
        var isChannel = window.Title.Contains('#') || window.Title.Contains("channel", StringComparison.OrdinalIgnoreCase);

        await LogAuditAsync("context.extracted", $"Window: {window.Title}", cancellationToken).ConfigureAwait(false);

        return new ConversationContext
        {
            AgentId = AgentId,
            Platform = Platform,
            ProcessName = window.ProcessName,
            WindowTitle = window.Title,
            ConversationTitle = conversationTitle,
            ConversationType = isThread ? "thread" : isChannel ? "channel" : "dm",
            IsActive = window.IsActive,
            UnreadCount = unread,
            Properties = new Dictionary<string, string>
            {
                ["hasMention"] = hasMention.ToString(),
                ["isThread"] = isThread.ToString(),
                ["isChannel"] = isChannel.ToString()
            },
            Summary = $"Slack {(isChannel ? "channel" : "conversation")}: {conversationTitle}. {unread} unread."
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
                Sender = "Slack",
                Subject = "Mention",
                Preview = $"Mentioned in {context.ConversationTitle}",
                Channel = context.ConversationType,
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
                Preview = $"{context.UnreadCount} unread in {context.ConversationTitle}",
                Channel = context.ConversationType,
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
        if (messages.Any(m => m.IsMention)) highlights.Add("Slack mentions pending");
        if (context.UnreadCount > 0) highlights.Add($"{context.UnreadCount} unread Slack messages");
        if (context.ConversationType == "thread") highlights.Add("Active thread discussion");

        return new CommunicationInsights
        {
            AgentId = AgentId,
            UnreadMessageCount = context.UnreadCount,
            MentionCount = messages.Count(m => m.IsMention),
            PriorityScore = Math.Min(1.0, context.UnreadCount * 0.07 + messages.Count(m => m.IsMention) * 0.3),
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
                "Slack mention detected",
                $"You were mentioned in {context.ConversationTitle}.",
                0.88));
        }

        if (context.ConversationType == "thread")
        {
            recommendations.Add(CreateRecommendation(AgentId, "Thread",
                "Active Slack thread",
                "A thread discussion is open. Consider summarizing key decisions.",
                0.7));
        }

        if (context.UnreadCount > 5)
        {
            recommendations.Add(CreateRecommendation(AgentId, "Channel",
                "High Slack activity",
                $"{context.UnreadCount} unread messages across Slack channels.",
                0.65));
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
                "Acknowledged — I'll take a look and respond shortly.",
                "Professional")
        ];
    }

    public override Task<IReadOnlyList<DraftAutomationRule>> GetSuggestedAutomationsAsync(CancellationToken cancellationToken = default)
    {
        return Task.FromResult<IReadOnlyList<DraftAutomationRule>>([
            new()
            {
                Name = "Notify on Slack mention",
                Description = "Draft: Alert when Slack window indicates a mention (requires approval)",
                Trigger = new AutomationTriggerDefinition
                {
                    TypeId = AutomationTypeIds.TriggerWindowTitleChanged,
                    Parameters = new() { ["processName"] = "slack" }
                },
                Actions =
                [
                    new AutomationActionDefinition
                    {
                        TypeId = AutomationTypeIds.ActionShowNotification,
                        Parameters = new() { ["message"] = "Slack mention — review when ready" }
                    }
                ]
            }
        ]);
    }
}
