using WinSpark.Domain.Entities;

namespace WinSpark.Domain.Interfaces.Repositories;

public interface IApplicationSnapshotRepository
{
    Task<long> InsertAsync(ApplicationSnapshotEntity snapshot, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<ApplicationSnapshotEntity>> GetRecentAsync(int count = 50, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<ApplicationSnapshotEntity>> GetByWindowHandleAsync(long windowHandle, int count = 20, CancellationToken cancellationToken = default);
}
