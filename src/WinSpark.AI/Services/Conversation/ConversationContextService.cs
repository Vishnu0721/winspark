using WinSpark.Domain.Constants;
using WinSpark.Domain.Interfaces.AI;
using WinSpark.Domain.Interfaces.Connectors;
using WinSpark.Domain.Interfaces.Engines;
using WinSpark.Domain.Models;
using WinSpark.Domain.Models.AI;
using WinSpark.Domain.Utilities;

namespace WinSpark.AI.Services.Conversation;

public sealed class ConversationContextService : IConversationContextService
{
    private static readonly TimeSpan SessionMaxAge = TimeSpan.FromMinutes(30);

    private readonly IApplicationConnectorRegistry _connectorRegistry;
    private readonly IWindowDiscoveryEngine _discoveryEngine;
    private readonly IWhatsAppOcrReader _ocrReader;
    private readonly IWhatsAppConversationSessionService _sessionService;

    public ConversationContextService(
        IApplicationConnectorRegistry connectorRegistry,
        IWindowDiscoveryEngine discoveryEngine,
        IWhatsAppOcrReader ocrReader,
        IWhatsAppConversationSessionService sessionService)
    {
        _connectorRegistry = connectorRegistry;
        _discoveryEngine = discoveryEngine;
        _ocrReader = ocrReader;
        _sessionService = sessionService;
    }

    public async Task<IntelligenceConversationContext> ExtractWhatsAppContextAsync(CancellationToken cancellationToken = default)
    {
        var session = _sessionService.Current;
        if (session is not null && session.IsCaptured && !session.IsExpired(SessionMaxAge))
        {
            var latestMessage = !WhatsAppOcrQualityHelper.IsGarbageMessage(session.LatestMessage)
                ? session.LatestMessage
                : WhatsAppOcrQualityHelper.PickLatestChronologicalMessage(session.LastMessages);
            if (string.IsNullOrWhiteSpace(latestMessage))
                latestMessage = session.LatestMessage;

            var thread = session.ThreadMessages;
            var priorMessages = thread.Count > 0
                ? thread
                    .Where(m => !string.Equals(m.Text.Trim(), latestMessage.Trim(), StringComparison.OrdinalIgnoreCase))
                    .Select(m => m.Text.Trim())
                    .TakeLast(WhatsAppThreadHelper.DefaultMaxThreadMessages - 1)
                    .ToList()
                : session.LastMessages
                    .Where(m => !string.Equals(m.Trim(), latestMessage.Trim(), StringComparison.OrdinalIgnoreCase))
                    .TakeLast(10)
                    .ToList();

            return new IntelligenceConversationContext
            {
                ChatName = session.ChatName,
                Participants = [session.ChatName],
                LatestMessage = latestMessage,
                LatestSender = session.ChatName,
                WhatsAppThread = thread.Count > 0
                    ? thread.TakeLast(WhatsAppThreadHelper.DefaultMaxThreadMessages).ToList()
                    : thread,
                PreviousMessages = priorMessages.Count > 0
                    ? priorMessages
                    : session.LastMessages
                        .Where(m => !string.Equals(m.Trim(), latestMessage.Trim(), StringComparison.OrdinalIgnoreCase))
                        .TakeLast(9)
                        .ToList(),
                Summary = session.ParsedMessagesText.Length > 0
                    ? session.ParsedMessagesText
                    : $"Chat '{session.ChatName}' — latest: {latestMessage}",
                Confidence = 0.9,
                CapturedAtUtc = session.CaptureTimestampUtc
            };
        }

        await _discoveryEngine.DiscoverAsync(cancellationToken).ConfigureAwait(false);
        var window = _discoveryEngine.CurrentSnapshot?.Windows
            .Where(w => w.ProcessName.Contains("WhatsApp", StringComparison.OrdinalIgnoreCase) &&
                        !WhatsAppWindowTitles.IsAuxiliary(w.Title))
            .OrderByDescending(w => WhatsAppWindowTitles.ScoreChatWindow(w.Title))
            .FirstOrDefault();

        var chatName = string.Empty;
        var messages = new List<string>();
        var confidence = 0.5;

        var connector = _connectorRegistry.GetConnector(WinSparkConstants.WhatsAppConnectorId);
        if (connector is not null)
        {
            var state = await connector.GetStateAsync(cancellationToken).ConfigureAwait(false);
            if (state.Properties.TryGetValue("ConversationTitle", out var title) && !string.IsNullOrWhiteSpace(title))
                chatName = title;
            else if (state.Properties.TryGetValue("NotificationSender", out var sender) && !string.IsNullOrWhiteSpace(sender))
                chatName = sender;

            var content = await connector.ReadContentAsync(chatName, cancellationToken).ConfigureAwait(false);
            if (content is not null && !string.IsNullOrWhiteSpace(content.Body))
            {
                messages = content.Body
                    .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Where(m => m.Length > 1)
                    .ToList();
                confidence = 0.75;
            }
        }

        if (window is not null)
        {
            try
            {
                var ocr = await _ocrReader.ReadConversationAsync(window, cancellationToken).ConfigureAwait(false);
                if (!string.IsNullOrWhiteSpace(ocr.ChatName))
                    chatName = string.IsNullOrWhiteSpace(chatName) ? ocr.ChatName : chatName;
                if (ocr.VisibleMessages.Count > 0)
                {
                    messages = ocr.VisibleMessages.ToList();
                    confidence = Math.Max(confidence, ocr.Confidence / 100.0);
                }
            }
            catch
            {
                // Connector read is primary; OCR enriches when available.
            }
        }

        if (string.IsNullOrWhiteSpace(chatName) && window is not null)
            chatName = window.Title.Replace("- WhatsApp", "", StringComparison.OrdinalIgnoreCase).Trim();

        messages = WhatsAppChatMessageFilter.FilterMessages(
            messages.Where(m => !string.IsNullOrWhiteSpace(m)));
        messages = messages.TakeLast(100).ToList();
        var latest = messages.LastOrDefault() ?? string.Empty;
        var previous = messages.Count > 1 ? messages.Take(messages.Count - 1).ToList() : [];

        return new IntelligenceConversationContext
        {
            ChatName = chatName,
            Participants = string.IsNullOrWhiteSpace(chatName) ? [] : [chatName],
            LatestMessage = latest,
            LatestSender = chatName,
            PreviousMessages = previous,
            Summary = BuildSummary(chatName, latest, previous.Count),
            Confidence = Math.Clamp(confidence, 0, 1)
        };
    }

    private static string BuildSummary(string chatName, string latest, int previousCount)
    {
        if (string.IsNullOrWhiteSpace(latest))
            return string.IsNullOrWhiteSpace(chatName) ? "No conversation content read." : $"Chat '{chatName}' — no messages captured.";

        return previousCount > 0
            ? $"Chat '{chatName}' — latest: {latest} (+{previousCount} prior message(s))"
            : $"Chat '{chatName}' — latest: {latest}";
    }
}
