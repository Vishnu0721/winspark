using WinSpark.AI.Agents.Communication;
using WinSpark.Domain.Interfaces.Connectors;
using WinSpark.Domain.Models;
using WinSpark.Domain.Models.Connectors;

namespace WinSpark.Infrastructure.Connectors.WhatsApp;

public sealed class ChatFingerprintService : IChatFingerprintService
{
    private readonly INotificationMonitorConnector _notificationMonitor;
    private readonly IWhatsAppReadStrategy _readStrategy;
    private readonly IVisualChatDetector _visualChatDetector;
    private readonly IVisualFingerprintService _visualFingerprint;

    public ChatFingerprintService(
        INotificationMonitorConnector notificationMonitor,
        IWhatsAppReadStrategy readStrategy,
        IVisualChatDetector visualChatDetector,
        IVisualFingerprintService visualFingerprint)
    {
        _notificationMonitor = notificationMonitor;
        _readStrategy = readStrategy;
        _visualChatDetector = visualChatDetector;
        _visualFingerprint = visualFingerprint;
    }

    public async Task<ChatFingerprint> CaptureAsync(WindowInfo window, CancellationToken cancellationToken = default)
    {
        var chatName = CommunicationWindowParser.ExtractConversationTitle(window.Title, "- WhatsApp");
        if (string.IsNullOrWhiteSpace(chatName) || chatName.Equals("WhatsApp", StringComparison.OrdinalIgnoreCase))
        {
            var visual = await _visualChatDetector.DetectAsync(window, cancellationToken).ConfigureAwait(false);
            chatName = visual.Detected ? visual.ChatName : string.Empty;
        }

        var read = await _readStrategy.ReadMessagesAsync(window.Handle, cancellationToken).ConfigureAwait(false);
        var messages = read.Content?
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(WhatsAppUiAutomation.IsMeaningfulMessageContent)
            .ToList() ?? [];

        var latest = await _notificationMonitor.GetWhatsAppNotificationsAsync(3, cancellationToken).ConfigureAwait(false);
        var notification = latest.FirstOrDefault();

        var visualFp = await _visualFingerprint.CaptureAsync(window, cancellationToken).ConfigureAwait(false);
        if (visualFp.Confidence >= 50)
        {
            if (string.IsNullOrWhiteSpace(chatName) && !string.IsNullOrWhiteSpace(visualFp.ChatName))
                chatName = visualFp.ChatName;
            if (visualFp.RecentMessages.Count > 0)
                messages = visualFp.RecentMessages.ToList();
        }

        return new ChatFingerprint
        {
            ChatName = chatName,
            WindowTitle = window.Title,
            LastMessage = messages.LastOrDefault() ?? string.Empty,
            RecentMessages = messages.TakeLast(5).ToList(),
            RecentSender = notification?.Sender ?? chatName,
            NotificationSender = notification?.Sender ?? string.Empty,
            ActivityState = window.IsActive ? "active" : "background",
            CapturedAtUtc = DateTime.UtcNow
        };
    }

    public (bool Valid, string Reason) Validate(ChatFingerprint before, ChatFingerprint after)
    {
        if (!before.MatchesContext(after))
        {
            if (FuzzyChatMatch(before.ChatName, after.ChatName))
                return (true, $"Fuzzy fingerprint match: '{before.ChatName}' ≈ '{after.ChatName}'");

            var messageOverlap = before.RecentMessages.Any(m =>
                after.RecentMessages.Any(a => FuzzyTextMatch(m, a)));
            if (messageOverlap && !string.IsNullOrWhiteSpace(before.ChatName))
                return (true, "Fuzzy fingerprint match via recent message overlap");

            return (false, $"Chat context changed: '{before.ChatName}' → '{after.ChatName}'");
        }

        if (!string.IsNullOrWhiteSpace(before.NotificationSender) &&
            !string.IsNullOrWhiteSpace(after.NotificationSender) &&
            !before.NotificationSender.Equals(after.NotificationSender, StringComparison.OrdinalIgnoreCase) &&
            !after.NotificationSender.Equals(before.ChatName, StringComparison.OrdinalIgnoreCase))
            return (false, "Notification sender does not match chat context");

        return (true, "Fingerprint context consistent");
    }

    private static bool FuzzyChatMatch(string a, string b)
    {
        if (string.IsNullOrWhiteSpace(a) || string.IsNullOrWhiteSpace(b))
            return false;
        if (a.Equals(b, StringComparison.OrdinalIgnoreCase))
            return true;
        var shorter = a.Length <= b.Length ? a : b;
        var longer = a.Length > b.Length ? a : b;
        return longer.Contains(shorter, StringComparison.OrdinalIgnoreCase);
    }

    private static bool FuzzyTextMatch(string a, string b) =>
        !string.IsNullOrWhiteSpace(a) && !string.IsNullOrWhiteSpace(b) &&
        (a.Equals(b, StringComparison.OrdinalIgnoreCase) ||
         a.Contains(b, StringComparison.OrdinalIgnoreCase) ||
         b.Contains(a, StringComparison.OrdinalIgnoreCase));
}
