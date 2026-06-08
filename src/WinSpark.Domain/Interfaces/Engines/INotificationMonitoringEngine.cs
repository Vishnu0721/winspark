using WinSpark.Domain.Entities;

namespace WinSpark.Domain.Interfaces.Engines;

public interface INotificationMonitoringEngine
{
    event EventHandler<NotificationEntity>? NotificationReceived;

    bool IsRunning { get; }
    IReadOnlyList<NotificationEntity> RecentNotifications { get; }

    Task StartAsync(CancellationToken cancellationToken = default);
    Task StopAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<NotificationEntity>> GetRecentNotificationsAsync(int count = 100, CancellationToken cancellationToken = default);
}
