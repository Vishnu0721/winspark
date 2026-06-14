using System.Text.RegularExpressions;

using WinSpark.AI.Agents.Communication;

using WinSpark.Domain.Interfaces.Connectors;

using WinSpark.Domain.Interfaces.Engines;

using WinSpark.Domain.Interfaces.Repositories;

using WinSpark.Domain.Models.Connectors;



namespace WinSpark.Infrastructure.Connectors.WhatsApp;



public sealed class NotificationMonitorConnector : INotificationMonitorConnector

{

    private readonly INotificationMonitoringEngine _notificationEngine;

    private readonly INotificationRepository _notificationRepository;



    public NotificationMonitorConnector(

        INotificationMonitoringEngine notificationEngine,

        INotificationRepository notificationRepository)

    {

        _notificationEngine = notificationEngine;

        _notificationRepository = notificationRepository;

    }



    public IReadOnlyList<CapturedAppNotification> GetWhatsAppNotifications(int limit = 20) =>

        GetWhatsAppNotificationsAsync(limit).GetAwaiter().GetResult();



    public async Task<IReadOnlyList<CapturedAppNotification>> GetWhatsAppNotificationsAsync(

        int limit = 20,

        CancellationToken cancellationToken = default)

    {

        var fromMemory = _notificationEngine.RecentNotifications

            .Where(IsWhatsAppNotification)

            .Select(MapNotification);



        var stored = await _notificationRepository.GetRecentAsync(limit * 3, cancellationToken).ConfigureAwait(false);

        var fromDatabase = stored.Where(IsWhatsAppNotification).Select(MapNotification);



        return fromMemory

            .Concat(fromDatabase)

            .GroupBy(n => n.NotificationId, StringComparer.OrdinalIgnoreCase)

            .Select(g => g.OrderByDescending(x => x.ReceivedAtUtc).First())

            .OrderByDescending(n => n.ReceivedAtUtc)

            .Take(limit)

            .ToList();

    }



    public int EstimateWhatsAppUnread()
    {
        var recent = GetWhatsAppNotifications(50)
            .Where(n => n.ReceivedAtUtc > DateTime.UtcNow.AddHours(-24))
            .ToList();
        if (recent.Count == 0)
            return 0;

        var fromTitles = recent.Sum(n => CommunicationWindowParser.ExtractUnreadCount(n.Title));
        if (fromTitles > 0)
            return fromTitles;

        var lastHour = recent.Count(n => n.ReceivedAtUtc > DateTime.UtcNow.AddHours(-1));
        return lastHour > 0 ? lastHour : Math.Min(recent.Count, 9);
    }



    public string? GetLatestWhatsAppPreview()

    {

        var latest = GetWhatsAppNotifications(1).FirstOrDefault();

        return latest?.Preview;

    }



    private static CapturedAppNotification MapNotification(Domain.Entities.NotificationEntity n) => new()

    {

        NotificationId = string.IsNullOrWhiteSpace(n.NotificationId) ? n.Id.ToString() : n.NotificationId,

        ApplicationName = n.ApplicationName,

        Title = n.Title,

        Message = n.Message,

        ReceivedAtUtc = n.ReceivedAtUtc,

        Sender = ExtractSender(n.Title, n.Message),

        Preview = string.IsNullOrWhiteSpace(n.Message) ? n.Title : n.Message

    };



    private static bool IsWhatsAppNotification(Domain.Entities.NotificationEntity n)
    {
        if (IsWinSparkNotification(n))
            return false;

        return n.ApplicationName.Contains("whatsapp", StringComparison.OrdinalIgnoreCase) ||
               n.AppUserModelId.Contains("whatsapp", StringComparison.OrdinalIgnoreCase) ||
               (n.Title.Contains("whatsapp", StringComparison.OrdinalIgnoreCase) &&
                !n.Title.Contains("Notify on", StringComparison.OrdinalIgnoreCase));
    }

    private static bool IsWinSparkNotification(Domain.Entities.NotificationEntity n) =>
        n.ApplicationName.Contains("winspark", StringComparison.OrdinalIgnoreCase) ||
        n.AppUserModelId.Contains("winspark", StringComparison.OrdinalIgnoreCase);



    private static string? ExtractSender(string title, string message)

    {

        var match = Regex.Match(title, @"^(.+?)(?:\s*-\s*|\s*:\s*)", RegexOptions.IgnoreCase);

        if (match.Success)

            return match.Groups[1].Value.Trim();

        return string.IsNullOrWhiteSpace(message) ? title : null;

    }

}


