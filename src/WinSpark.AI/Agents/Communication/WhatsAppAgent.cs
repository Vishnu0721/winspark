using WinSpark.Domain.Constants;
using WinSpark.Domain.Interfaces.AI;
using WinSpark.Domain.Interfaces.Engines;
using WinSpark.Domain.Interfaces.Repositories;
using WinSpark.Domain.Models.Agents;
using WinSpark.Domain.Models.AI;
using WinSpark.Domain.Models.Automation;
using WinSpark.Domain.Models.Communication;

namespace WinSpark.AI.Agents.Communication;

public sealed class WhatsAppAgent : CommunicationAgentBase
{
    public const string Id = "whatsapp-agent";

    private readonly IWindowDiscoveryEngine _discoveryEngine;
    private readonly IWindowIntelligenceEngine? _intelligenceEngine;
    private readonly ISettingsRepository? _settingsRepository;

    public WhatsAppAgent(IWindowDiscoveryEngine discoveryEngine, IAISafetyService safetyService) : this(discoveryEngine, null, null, safetyService) { }

    public WhatsAppAgent(IWindowDiscoveryEngine discoveryEngine, IWindowIntelligenceEngine? intelligenceEngine, IAISafetyService safetyService)
        : this(discoveryEngine, intelligenceEngine, null, safetyService) { }

    public WhatsAppAgent(IWindowDiscoveryEngine discoveryEngine, IWindowIntelligenceEngine? intelligenceEngine, ISettingsRepository? settingsRepository, IAISafetyService safetyService) : base(safetyService)
    {
        _discoveryEngine = discoveryEngine;
        _intelligenceEngine = intelligenceEngine;
        _settingsRepository = settingsRepository;
    }

    public override string AgentId => Id;
    public override string DisplayName => "WhatsApp Desktop Agent";
    public override string Description => "Conversation detection, unread messages, summaries, and suggested responses for WhatsApp Desktop. No autonomous sending.";
    public override string Version => "1.0.0";
    public override string Platform => "WhatsApp";

    public override AgentCapabilities Capabilities => new()
    {
        Flags = AgentCapabilityFlags.ApplicationDetection | AgentCapabilityFlags.ContextExtraction |
                AgentCapabilityFlags.Recommendations | AgentCapabilityFlags.SuggestedAutomations |
                AgentCapabilityFlags.MessageAwareness | AgentCapabilityFlags.ConversationAnalysis |
                AgentCapabilityFlags.DraftResponses,
        Features = ["Conversation Detection", "Unread Messages", "Message Summaries",
                    "Context Extraction", "Suggested Responses", "Draft Automations"]
    };

    public override IReadOnlyList<string> SupportedProcessNames { get; } = ["WhatsApp", "WhatsApp.Root", "ApplicationFrameHost"];

    public async Task<WhatsAppDetectionSnapshot> GetDetectionSnapshotAsync(CancellationToken cancellationToken = default)
    {
        var result = await WhatsAppDetector.DetectAsync(_discoveryEngine, _intelligenceEngine, cancellationToken).ConfigureAwait(false);
        return new WhatsAppDetectionSnapshot
        {
            IsInstalled = result.IsInstalled,
            IsRunning = result.IsRunning,
            InstallSource = result.InstallSource,
            ExecutablePath = result.ExecutablePath,
            ProcessCount = result.Processes.Count,
            MainWindowTitle = result.MainWindow?.Title,
            HasConversationList = result.HasConversationList,
            HasChatWindow = result.HasChatWindow,
            HasMessageInput = result.HasMessageInput,
            HasSendButton = result.HasSendButton,
            DetectionPaths = result.DetectionPaths
        };
    }

    public override async Task<ConversationContext> ExtractConversationContextAsync(CancellationToken cancellationToken = default)
    {
        var detection = await WhatsAppDetector.DetectAsync(_discoveryEngine, _intelligenceEngine, cancellationToken).ConfigureAwait(false);
        var window = detection.MainWindow
            ?? _discoveryEngine.CurrentSnapshot?.Windows.FirstOrDefault(w => w.IsActive && WhatsAppDetector.IsWhatsAppWindow(w));

        if (window is null)
        {
            var status = detection.IsInstalled
                ? "WhatsApp Desktop is installed but not currently open."
                : "WhatsApp Desktop is not detected on this system.";
            return new ConversationContext
            {
                AgentId = AgentId,
                Platform = Platform,
                ProcessName = "WhatsApp",
                Summary = status,
                ConversationType = "chat",
                Properties = new Dictionary<string, string>
                {
                    ["isInstalled"] = detection.IsInstalled.ToString(),
                    ["installSource"] = detection.InstallSource
                }
            };
        }

        var unread = CommunicationWindowParser.ExtractUnreadCount(window.Title);
        var conversationTitle = CommunicationWindowParser.ExtractConversationTitle(window.Title, "- WhatsApp");

        await LogAuditAsync("context.extracted", $"Window: {window.Title}", cancellationToken).ConfigureAwait(false);

        return new ConversationContext
        {
            AgentId = AgentId,
            Platform = Platform,
            ProcessName = window.ProcessName,
            WindowTitle = window.Title,
            ConversationTitle = conversationTitle,
            ConversationType = "chat",
            IsActive = window.IsActive,
            UnreadCount = unread,
            Properties = new Dictionary<string, string>
            {
                ["platform"] = "desktop",
                ["noAutoSend"] = "true",
                ["isInstalled"] = detection.IsInstalled.ToString(),
                ["installSource"] = detection.InstallSource,
                ["hasConversationList"] = detection.HasConversationList.ToString(),
                ["hasMessageInput"] = detection.HasMessageInput.ToString(),
                ["hasSendButton"] = detection.HasSendButton.ToString(),
                ["deepContextEnabled"] = (await IsDeepContextEnabledAsync(cancellationToken).ConfigureAwait(false)).ToString(),
                ["messageContentRead"] = "false"
            },
            Summary = unread > 0
                ? $"WhatsApp: {unread} unread in '{conversationTitle}'."
                : $"WhatsApp: chatting with '{conversationTitle}'."
        };
    }

    public override async Task<IReadOnlyList<MessageContext>> ExtractMessagesAsync(CancellationToken cancellationToken = default)
    {
        var context = await ExtractConversationContextAsync(cancellationToken).ConfigureAwait(false);
        if (context.UnreadCount == 0 && !context.IsActive)
            return [];

        var deepContext = await IsDeepContextEnabledAsync(cancellationToken).ConfigureAwait(false);
        var preview = deepContext
            ? (context.UnreadCount > 0
                ? $"{context.UnreadCount} unread message(s) from {context.ConversationTitle}"
                : $"Active conversation with {context.ConversationTitle}")
            : (context.UnreadCount > 0
                ? $"{context.UnreadCount} unread indicator(s) — message content not read"
                : "Conversation active — message content protected");

        return
        [
            new MessageContext
            {
                ConversationId = context.ContextId,
                Sender = context.ConversationTitle,
                Preview = preview,
                Channel = "whatsapp",
                IsUnread = context.UnreadCount > 0
            }
        ];
    }

    private async Task<bool> IsDeepContextEnabledAsync(CancellationToken cancellationToken)
    {
        if (_settingsRepository is null)
            return false;
        var val = await _settingsRepository.GetValueAsync(WinSparkConstants.SettingsWhatsAppDeepContextAccess, cancellationToken).ConfigureAwait(false);
        return string.Equals(val, "true", StringComparison.OrdinalIgnoreCase);
    }

    public override async Task<CommunicationInsights> GetInsightsAsync(CancellationToken cancellationToken = default)
    {
        var context = await ExtractConversationContextAsync(cancellationToken).ConfigureAwait(false);
        var highlights = new List<string>();
        if (context.UnreadCount > 0) highlights.Add($"{context.UnreadCount} unread WhatsApp messages");

        return new CommunicationInsights
        {
            AgentId = AgentId,
            UnreadMessageCount = context.UnreadCount,
            PriorityScore = Math.Min(1.0, context.UnreadCount * 0.12),
            Highlights = highlights
        };
    }

    public override async Task<IReadOnlyList<CommunicationRecommendation>> GetCommunicationRecommendationsAsync(CancellationToken cancellationToken = default)
    {
        var context = await ExtractConversationContextAsync(cancellationToken).ConfigureAwait(false);
        var recommendations = new List<CommunicationRecommendation>();

        if (context.UnreadCount > 0)
        {
            recommendations.Add(CreateRecommendation(AgentId, "Unread",
                "Unread WhatsApp messages",
                $"{context.UnreadCount} unread message(s) from {context.ConversationTitle}. Review when ready.",
                0.75));
        }

        recommendations.Add(CreateRecommendation(AgentId, "Security",
            "No autonomous sending",
            "WhatsApp responses are draft-only. User must manually send all messages.",
            1.0));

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
                "Hi! Thanks for your message. I'll get back to you soon.",
                "Casual")
        ];
    }

    public override Task<IReadOnlyList<DraftAutomationRule>> GetSuggestedAutomationsAsync(CancellationToken cancellationToken = default)
    {
        return Task.FromResult<IReadOnlyList<DraftAutomationRule>>([
            new()
            {
                Name = "Notify on WhatsApp unread",
                Description = "Draft: Show notification when WhatsApp has unread messages (requires approval, no auto-send)",
                Trigger = new AutomationTriggerDefinition
                {
                    TypeId = AutomationTypeIds.TriggerWindowTitleChanged,
                    Parameters = new() { ["processName"] = "WhatsApp" }
                },
                Actions =
                [
                    new AutomationActionDefinition
                    {
                        TypeId = AutomationTypeIds.ActionShowNotification,
                        Parameters = new() { ["message"] = "WhatsApp unread messages — review manually" }
                    }
                ]
            }
        ]);
    }
}
