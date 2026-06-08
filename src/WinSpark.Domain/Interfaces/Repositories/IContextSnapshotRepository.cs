using WinSpark.Domain.Entities;

namespace WinSpark.Domain.Interfaces.Repositories;

public interface IContextSnapshotRepository
{
    Task<long> InsertAsync(ContextSnapshotEntity snapshot, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<ContextSnapshotEntity>> GetRecentAsync(int limit = 20, CancellationToken cancellationToken = default);
    Task<ContextSnapshotEntity?> GetBySnapshotIdAsync(string snapshotId, CancellationToken cancellationToken = default);
}
