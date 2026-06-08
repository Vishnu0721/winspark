using WinSpark.Domain.Entities;

namespace WinSpark.Domain.Interfaces.Repositories;

public interface ILogRepository
{
    Task<long> InsertAsync(LogEntity log, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<LogEntity>> GetRecentAsync(int count = 200, CancellationToken cancellationToken = default);
}
