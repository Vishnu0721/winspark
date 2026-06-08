using WinSpark.Domain.Entities;
using WinSpark.Domain.Models.AI;

namespace WinSpark.Domain.Interfaces.Repositories;

public interface IAIUsageRepository
{
    Task<long> InsertAsync(AIUsageEntity usage, CancellationToken cancellationToken = default);
    Task<AIUsageSummary> GetSummaryAsync(DateTime? sinceUtc = null, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<AIUsageEntity>> GetRecentAsync(int limit = 100, CancellationToken cancellationToken = default);
}
