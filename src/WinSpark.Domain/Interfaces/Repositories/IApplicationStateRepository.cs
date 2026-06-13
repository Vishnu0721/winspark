using WinSpark.Domain.Entities;

namespace WinSpark.Domain.Interfaces.Repositories;

public interface IApplicationStateRepository
{
    Task<long> InsertAsync(ApplicationStateEntity state, CancellationToken cancellationToken = default);
    Task<ApplicationStateEntity?> GetLatestAsync(string appName, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<ApplicationStateEntity>> GetHistoryAsync(string appName, int limit = 20, CancellationToken cancellationToken = default);
    Task<int> GetNextVersionAsync(string appName, CancellationToken cancellationToken = default);
}
