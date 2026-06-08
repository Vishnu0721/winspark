using WinSpark.Domain.Entities;

namespace WinSpark.Domain.Interfaces.Repositories;

public interface IIntentHistoryRepository
{
    Task<long> InsertAsync(IntentHistoryEntity intent, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<IntentHistoryEntity>> GetRecentAsync(int limit = 50, CancellationToken cancellationToken = default);
    Task MarkApprovedAsync(long id, CancellationToken cancellationToken = default);
    Task MarkRejectedAsync(long id, CancellationToken cancellationToken = default);
}
