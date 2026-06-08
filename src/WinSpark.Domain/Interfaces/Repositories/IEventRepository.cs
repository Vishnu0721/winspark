using WinSpark.Domain.Entities;

namespace WinSpark.Domain.Interfaces.Repositories;

public interface IEventRepository
{
    Task<long> InsertAsync(EventEntity eventEntity, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<EventEntity>> GetRecentAsync(int count = 100, CancellationToken cancellationToken = default);
}
