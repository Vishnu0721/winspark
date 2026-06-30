using WinSpark.AI.Agents.Communication;
using WinSpark.Domain.Constants;
using WinSpark.Domain.Interfaces.AI;
using WinSpark.Domain.Interfaces.Connectors;
using WinSpark.Domain.Interfaces.Engines;
using WinSpark.Domain.Interfaces.Repositories;
using WinSpark.Domain.Models.Agents;
using WinSpark.Domain.Models.AI;
using WinSpark.Domain.Models.Automation;
using WinSpark.Domain.Models.Communication;
using WinSpark.Domain.Utilities;

namespace WinSpark.AI.Agents.Communication;

public sealed class WhatsAppAgent : CommunicationAgentBase
{
    public const string Id = "whatsapp-agent";

    private readonly IWindowDiscoveryEngine _discoveryEngine;
    private readonly IWindowIntelligenceEngine? _intelligenceEngine;
    private readonly ISettingsRepository? _settingsRepository;
    private readonly IApplicationConnectorRegistry? _connectorRegistry;

    public WhatsAppAgent(IWindowDiscoveryEngine discoveryEngine, IAISafetyService safetyService) : this(discoveryEngine, null, null, null, safetyService) { }

    public WhatsAppAgent(IWindowDiscoveryEngine discoveryEngine, IWindowIntelligenceEngine? intelligenceEngine, IAISafetyService safetyService)
        : this(discoveryEngine, intelligenceEngine, null, null, safetyService) { }

    public WhatsAppAgent(IWindowDiscoveryEngine discoveryEngine, IWindowIntelligenceEngine? intelligenceEngine, ISettingsRepository? settingsRepository, IAISafetyService safetyService)
        : this(discoveryEngine, intelligenceEngine, settingsRepository, null, safetyService) { }

    public WhatsAppAgent(
        IWindowDiscoveryEngine discoveryEngine,
        IWindowIntelligenceEngine? intelligenceEngine,
        ISettingsRepository? settingsRepository,
        IApplicationConnectorRegistry? connectorRegistry,
        IAISafetyService safetyService) : base(safetyService)
    {
        _discoveryEngine = discoveryEngine;
        _intelligenceEngine = intelligenceEngine;
        _settingsRepository = settingsRepository;
        _connectorRegistry = connectorRegistry;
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

    public override IReadOnlyList<string> SupportedProcessNames { get; } =
        ["WhatsApp", "WhatsApp.Root", "Whatsapp.root", "ApplicationFrameHost"];

    public override bool SupportsProcess(string processName)
    {
        if (string.IsNullOrWhiteSpace(processName))
            return false;

        if (processName.Contains("whatsapp", StringComparison.OrdinalIgnoreCase))
            return true;

        if (WhatsAppWindowTitles.IsWebViewHostProcess(processName))
        {
            var snapshot = _discoveryEngine.CurrentSnapshot;
            return snapshot?.Windows.Any(w =>
                WhatsAppWindowTitles.IsObservationTarget(w.ProcessName, w.Title)) == true;
        }

        return base.SupportsProcess(processName);
    }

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
        await _discoveryEngine.DiscoverAsync(cancellationToken).ConfigureAwait(false);
        var detection = await WhatsAppDetector.DetectAsync(_discoveryEngine, _intelligenceEngine, cancellationToken).ConfigureAwait(false);
        var window = detection.MainWindow
            ?? _discoveryEngine.CurrentSnapshot?.Windows
                .Where(w => WhatsAppWindowTitles.IsObservationTarget(w.ProcessName, w.Title))
                .OrderByDescending(w => WhatsAppWindowTitles.ScoreObservationWindow(w.ProcessName, w.Title))
                .ThenByDescending(w => w.IsActive)
                .FirstOrDefault();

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
        var messagePreview = string.Empty;
        var deepContext = await IsDeepContextEnabledAsync(cancellationToken).ConfigureAwait(false);

        if (_connectorRegistry?.GetConnector(WinSparkConstants.WhatsAppConnectorId) is { } connector)
        {
            try
            {
                var state = await connector.GetStateAsync(cancellationToken).ConfigureAwait(false);
                if (state.Properties.TryGetValue("UnreadCount", out var unreadText) &&
                    int.TryParse(unreadText, out var connectorUnread))
                    unread = Math.Max(unread, connectorUnread);

                if (state.Properties.TryGetValue("ConversationTitle", out var connectorTitle) &&
                    !string.IsNullOrWhiteSpace(connectorTitle) &&
                    !connectorTitle.Equals("WhatsApp", StringComparison.OrdinalIgnoreCase))
                    conversationTitle = connectorTitle;
                else if (state.Properties.TryGetValue("NotificationSender", out var notifySender) &&
                         !string.IsNullOrWhiteSpace(notifySender) &&
                         !notifySender.Equals("WhatsApp", StringComparison.OrdinalIgnoreCase))
                    conversationTitle = notifySender;

                if (deepContext)
                {
                    var content = await connector.ReadContentAsync(conversationTitle, cancellationToken).ConfigureAwait(false);
                    if (content is not null && !string.IsNullOrWhiteSpace(content.Body))
                    {
                        var lines = content.Body.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                        messagePreview = lines.LastOrDefault() ?? string.Empty;
                    }
                }
            }
            catch
            {
                // Fall back to window-title metadata.
            }
        }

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
                ["deepContextEnabled"] = deepContext.ToString(),
                ["messageContentRead"] = deepContext && !string.IsNullOrWhiteSpace(messagePreview) ? "true" : "false",
                ["lastMessagePreview"] = messagePreview
            },
            Summary = BuildSummary(unread, conversationTitle, messagePreview, deepContext)
        };
    }

    private static string BuildSummary(int unread, string conversationTitle, string messagePreview, bool deepContext)
    {
        if (unread > 0)
            return $"WhatsApp: {unread} unread in '{conversationTitle}'.";

        if (deepContext && !string.IsNullOrWhiteSpace(messagePreview))
            return $"WhatsApp: '{conversationTitle}' — latest: {messagePreview}";

        return $"WhatsApp: chatting with '{conversationTitle}'.";
    }

    public override async Task<IReadOnlyList<MessageContext>> ExtractMessagesAsync(CancellationToken cancellationToken = default)
    {
        var context = await ExtractConversationContextAsync(cancellationToken).ConfigureAwait(false);
        var hasCachedPreview = context.Properties.TryGetValue("lastMessagePreview", out var cachedPreview) &&
                               !string.IsNullOrWhiteSpace(cachedPreview);
        if (context.UnreadCount == 0 && !context.IsActive && !hasCachedPreview)
            return [];

        var deepContext = await IsDeepContextEnabledAsync(cancellationToken).ConfigureAwait(false);
        if (deepContext && _connectorRegistry?.GetConnector(WinSparkConstants.WhatsAppConnectorId) is { } connector)
        {
            try
            {
                var content = await connector.ReadContentAsync(context.ConversationTitle, cancellationToken).ConfigureAwait(false);
                if (content is not null && !string.IsNullOrWhiteSpace(content.Body))
                {
                    var lines = content.Body.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                    return lines.TakeLast(5).Select(line => new MessageContext
                    {
                        ConversationId = context.ContextId,
                        Sender = content.Sender,
                        Preview = line,
                        Channel = "whatsapp",
                        IsUnread = context.UnreadCount > 0
                    }).ToList();
                }
            }
            catch
            {
                // Fall back to metadata-only preview below.
            }
        }

        var previewText = hasCachedPreview
            ? cachedPreview!
            : deepContext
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
                Preview = previewText,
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
                Description = "Draft: Show notification when WhatsApp window title shows unread count (requires approval)",
                Trigger = new AutomationTriggerDefinition
                {
                    TypeId = AutomationTypeIds.TriggerWindowTitleChanged,
                    Parameters = new() { ["processName"] = "WhatsApp" }
                },
                Conditions =
                [
                    new AutomationConditionDefinition
                    {
                        TypeId = AutomationTypeIds.ConditionProcessNameContains,
                        Parameters = new() { ["text"] = "WhatsApp" }
                    },
                    new AutomationConditionDefinition
                    {
                        TypeId = AutomationTypeIds.ConditionWindowTitleContains,
                        Parameters = new() { ["text"] = "unread" }
                    }
                ],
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
