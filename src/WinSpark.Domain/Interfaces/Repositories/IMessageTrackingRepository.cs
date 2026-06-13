using WinSpark.Domain.Entities;

namespace WinSpark.Domain.Interfaces.Repositories;

public interface IMessageTrackingRepository
{
    Task InsertAsync(MessageTrackingEntity record, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<MessageTrackingEntity>> SearchAsync(string? messageText = null, int limit = 50, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<MessageTrackingEntity>> GetRecentAsync(int limit = 100, CancellationToken cancellationToken = default);
}
