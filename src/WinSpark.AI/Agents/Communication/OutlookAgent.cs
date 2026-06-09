using WinSpark.Domain.Constants;
using WinSpark.Domain.Interfaces.AI;
using WinSpark.Domain.Interfaces.Engines;
using WinSpark.Domain.Models;
using WinSpark.Domain.Models.Agents;
using WinSpark.Domain.Models.AI;
using WinSpark.Domain.Models.Automation;
using WinSpark.Domain.Models.Communication;

namespace WinSpark.AI.Agents.Communication;

public sealed class OutlookAgent : CommunicationAgentBase
{
    public const string Id = "outlook-agent";

    private readonly IWindowDiscoveryEngine _discoveryEngine;
    private readonly IWindowIntelligenceEngine? _intelligenceEngine;

    public OutlookAgent(IWindowDiscoveryEngine discoveryEngine, IAISafetyService safetyService) : this(discoveryEngine, null, safetyService) { }

    public OutlookAgent(IWindowDiscoveryEngine discoveryEngine, IWindowIntelligenceEngine? intelligenceEngine, IAISafetyService safetyService) : base(safetyService)
    {
        _discoveryEngine = discoveryEngine;
        _intelligenceEngine = intelligenceEngine;
    }

    public override string AgentId => Id;
    public override string DisplayName => "Outlook Agent";
    public override string Description => "Email awareness, inbox monitoring, thread analysis, and meeting detection for Microsoft Outlook.";
    public override string Version => "1.0.0";
    public override string Platform => "Outlook";

    public override AgentCapabilities Capabilities => new()
    {
        Flags = AgentCapabilityFlags.ApplicationDetection | AgentCapabilityFlags.ContextExtraction |
                AgentCapabilityFlags.Recommendations | AgentCapabilityFlags.SuggestedAutomations |
                AgentCapabilityFlags.EmailAwareness | AgentCapabilityFlags.MeetingAwareness |
                AgentCapabilityFlags.DraftResponses,
        Features = ["Email Detection", "Inbox Monitoring", "Thread Analysis", "Priority Detection",
                    "Meeting Detection", "Suggested Replies", "Suggested Rules", "Draft Automations"]
    };

    public override IReadOnlyList<string> SupportedProcessNames { get; } = ["OUTLOOK", "olk"];

    public async Task<OutlookAccessibilitySnapshot> GetAccessibilitySnapshotAsync(CancellationToken cancellationToken = default)
    {
        var snapshot = _discoveryEngine.CurrentSnapshot;
        var window = snapshot?.Windows is not null
            ? CommunicationWindowParser.FindActiveWindow(snapshot.Windows, SupportsProcess)
            : null;

        if (window is null || _intelligenceEngine is null)
        {
            return new OutlookAccessibilitySnapshot
            {
                UnreadCount = window is not null ? CommunicationWindowParser.ExtractUnreadCount(window.Title) : 0,
                HasInbox = window?.Title.Contains("Inbox", StringComparison.OrdinalIgnoreCase) == true
            };
        }

        var elements = new Dictionary<string, object>();
        string? subject = null, sender = null;
        var hasMessageList = false;
        var hasSelectedEmail = false;
        var hasMeetingInvites = CommunicationWindowParser.IsMeetingRelated(window.Title);

        try
        {
            var analysis = await _intelligenceEngine.AnalyzeWindowAsync(window, cancellationToken).ConfigureAwait(false);
            if (analysis.IsSuccess && analysis.RootControl is not null)
            {
                var labels = CollectLabels(analysis.RootControl);
                elements["controlCount"] = labels.Count;
                elements["sampleControls"] = labels.Take(20).ToList();

                hasMessageList = labels.Any(l => l.Contains("message", StringComparison.OrdinalIgnoreCase) ||
                                                 l.Contains("list", StringComparison.OrdinalIgnoreCase) ||
                                                 l.Contains("table", StringComparison.OrdinalIgnoreCase));
                hasSelectedEmail = labels.Any(l => l.Contains("subject", StringComparison.OrdinalIgnoreCase) ||
                                                   l.Contains("from:", StringComparison.OrdinalIgnoreCase));

                subject = labels.FirstOrDefault(l => l.Contains("subject", StringComparison.OrdinalIgnoreCase))
                    ?? CommunicationWindowParser.ExtractConversationTitle(window.Title, "- Outlook");
                sender = labels.FirstOrDefault(l => l.StartsWith("from", StringComparison.OrdinalIgnoreCase));
                hasMeetingInvites = hasMeetingInvites || labels.Any(l => l.Contains("meeting", StringComparison.OrdinalIgnoreCase) ||
                                                                         l.Contains("calendar", StringComparison.OrdinalIgnoreCase));
            }
        }
        catch (Exception ex)
        {
            elements["error"] = ex.Message;
        }

        return new OutlookAccessibilitySnapshot
        {
            HasInbox = window.Title.Contains("Inbox", StringComparison.OrdinalIgnoreCase),
            HasMessageList = hasMessageList,
            HasSelectedEmail = hasSelectedEmail || !string.IsNullOrEmpty(subject),
            Subject = subject ?? CommunicationWindowParser.ExtractConversationTitle(window.Title, "- Outlook"),
            Sender = sender,
            HasMeetingInvites = hasMeetingInvites,
            UnreadCount = CommunicationWindowParser.ExtractUnreadCount(window.Title),
            AccessibleElements = elements
        };
    }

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
                ProcessName = "OUTLOOK",
                Summary = "Outlook is not currently open.",
                ConversationType = "email"
            };
        }

        var accessibility = await GetAccessibilitySnapshotAsync(cancellationToken).ConfigureAwait(false);
        var unread = accessibility.UnreadCount;
        var conversationTitle = accessibility.Subject ?? CommunicationWindowParser.ExtractConversationTitle(window.Title, "- Outlook");
        var isInbox = accessibility.HasInbox;
        var isMeeting = accessibility.HasMeetingInvites || CommunicationWindowParser.IsMeetingRelated(window.Title);

        await LogAuditAsync("context.extracted", $"Window: {window.Title}", cancellationToken).ConfigureAwait(false);

        return new ConversationContext
        {
            AgentId = AgentId,
            Platform = Platform,
            ProcessName = window.ProcessName,
            WindowTitle = window.Title,
            ConversationTitle = conversationTitle,
            ConversationType = isMeeting ? "meeting" : isInbox ? "inbox" : "email",
            IsActive = window.IsActive,
            UnreadCount = unread,
            Properties = new Dictionary<string, string>
            {
                ["isInbox"] = isInbox.ToString(),
                ["isMeetingView"] = isMeeting.ToString(),
                ["isHighPriority"] = CommunicationWindowParser.IsHighPriority(window.Title).ToString(),
                ["hasMessageList"] = accessibility.HasMessageList.ToString(),
                ["hasSelectedEmail"] = accessibility.HasSelectedEmail.ToString(),
                ["sender"] = accessibility.Sender ?? string.Empty,
                ["subject"] = accessibility.Subject ?? string.Empty
            },
            Summary = isInbox
                ? $"Outlook Inbox: {unread} unread messages detected."
                : $"Outlook: viewing '{conversationTitle}'."
        };
    }

    private static List<string> CollectLabels(UiControlInfo node)
    {
        var labels = new List<string>();
        if (!string.IsNullOrWhiteSpace(node.Name))
            labels.Add(node.Name);
        if (!string.IsNullOrWhiteSpace(node.Value))
            labels.Add(node.Value);
        foreach (var child in node.Children)
            labels.AddRange(CollectLabels(child));
        return labels;
    }

    public override async Task<IReadOnlyList<MessageContext>> ExtractMessagesAsync(CancellationToken cancellationToken = default)
    {
        var context = await ExtractConversationContextAsync(cancellationToken).ConfigureAwait(false);
        if (!context.IsActive && context.UnreadCount == 0)
            return [];

        var messages = new List<MessageContext>();
        if (context.UnreadCount > 0)
        {
            messages.Add(new MessageContext
            {
                ConversationId = context.ContextId,
                Sender = "Inbox",
                Subject = context.ConversationTitle,
                Preview = $"{context.UnreadCount} unread email(s) in inbox",
                Channel = "email",
                IsUnread = true,
                IsHighPriority = context.Properties.TryGetValue("isHighPriority", out var hp) && bool.Parse(hp)
            });
        }

        if (context.ConversationType == "email" && !string.IsNullOrEmpty(context.ConversationTitle))
        {
            messages.Add(new MessageContext
            {
                ConversationId = context.ContextId,
                Sender = "Thread",
                Subject = context.ConversationTitle,
                Preview = $"Active email thread: {context.ConversationTitle}",
                Channel = "email",
                IsUnread = context.UnreadCount > 0
            });
        }

        return messages;
    }

    public override async Task<CommunicationInsights> GetInsightsAsync(CancellationToken cancellationToken = default)
    {
        var context = await ExtractConversationContextAsync(cancellationToken).ConfigureAwait(false);
        var messages = await ExtractMessagesAsync(cancellationToken).ConfigureAwait(false);

        var priorityScore = Math.Min(1.0, context.UnreadCount * 0.1 +
            (context.Properties.TryGetValue("isHighPriority", out var hp) && bool.Parse(hp) ? 0.3 : 0));

        var highlights = new List<string>();
        if (context.UnreadCount > 0) highlights.Add($"{context.UnreadCount} unread emails");
        if (context.ConversationType == "meeting") highlights.Add("Meeting-related view active");

        return new CommunicationInsights
        {
            AgentId = AgentId,
            UnreadMessageCount = context.UnreadCount,
            HighPriorityCount = messages.Count(m => m.IsHighPriority),
            UpcomingMeetingCount = context.ConversationType == "meeting" ? 1 : 0,
            PriorityScore = priorityScore,
            Highlights = highlights
        };
    }

    public override async Task<IReadOnlyList<CommunicationRecommendation>> GetCommunicationRecommendationsAsync(CancellationToken cancellationToken = default)
    {
        var context = await ExtractConversationContextAsync(cancellationToken).ConfigureAwait(false);
        var recommendations = new List<CommunicationRecommendation>();

        if (context.UnreadCount > 5)
        {
            recommendations.Add(CreateRecommendation(AgentId, "Inbox",
                "High unread email count",
                $"You have {context.UnreadCount} unread emails. Consider reviewing priority messages first.",
                0.8));
        }

        if (context.Properties.TryGetValue("isHighPriority", out var hp) && bool.Parse(hp))
        {
            recommendations.Add(CreateRecommendation(AgentId, "Priority",
                "High-priority email detected",
                "An urgent or important email may need your attention.",
                0.85));
        }

        if (context.ConversationType == "meeting")
        {
            recommendations.Add(CreateRecommendation(AgentId, "Meeting",
                "Meeting context active",
                "You're viewing a meeting-related item. Review agenda and prepare talking points.",
                0.7));
        }

        return recommendations;
    }

    public override async Task<IReadOnlyList<DraftResponse>> GetDraftResponsesAsync(CancellationToken cancellationToken = default)
    {
        var context = await ExtractConversationContextAsync(cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrEmpty(context.ConversationTitle) || context.ConversationType == "inbox")
            return [];

        return
        [
            CreateDraftResponse(AgentId, context.ConversationTitle,
                $"Re: {context.ConversationTitle}",
                "Thank you for your email. I have reviewed your message and will follow up shortly.\n\nBest regards",
                "Professional")
        ];
    }

    public override Task<IReadOnlyList<DraftAutomationRule>> GetSuggestedAutomationsAsync(CancellationToken cancellationToken = default)
    {
        return Task.FromResult<IReadOnlyList<DraftAutomationRule>>([
            new()
            {
                Name = "Notify on high-priority Outlook email",
                Description = "Draft: Show notification when Outlook window title indicates urgent email (requires approval)",
                Trigger = new AutomationTriggerDefinition
                {
                    TypeId = AutomationTypeIds.TriggerWindowTitleChanged,
                    Parameters = new() { ["processName"] = "OUTLOOK" }
                },
                Actions =
                [
                    new AutomationActionDefinition
                    {
                        TypeId = AutomationTypeIds.ActionShowNotification,
                        Parameters = new() { ["message"] = "High-priority Outlook email detected — review required" }
                    }
                ]
            },
            new()
            {
                Name = "Remind to process inbox",
                Description = "Draft: Daily reminder when Outlook inbox has unread messages (requires approval)",
                Trigger = new AutomationTriggerDefinition
                {
                    TypeId = AutomationTypeIds.TriggerWindowActivated,
                    Parameters = new() { ["processName"] = "OUTLOOK" }
                },
                Actions =
                [
                    new AutomationActionDefinition
                    {
                        TypeId = AutomationTypeIds.ActionShowNotification,
                        Parameters = new() { ["message"] = "Outlook activated — check unread emails" }
                    }
                ]
            }
        ]);
    }
}
