using WinSpark.Domain.Entities;

namespace WinSpark.Domain.Interfaces.Repositories;

public interface INotificationRepository
{
    Task<long> InsertAsync(NotificationEntity notification, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<NotificationEntity>> GetRecentAsync(int count = 100, CancellationToken cancellationToken = default);
    Task<bool> ExistsAsync(string notificationId, CancellationToken cancellationToken = default);
}
