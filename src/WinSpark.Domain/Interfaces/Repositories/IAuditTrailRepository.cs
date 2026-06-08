using WinSpark.Domain.Entities;

namespace WinSpark.Domain.Interfaces.Repositories;

public interface IAuditTrailRepository
{
    Task<long> InsertAsync(AuditTrailEntity entry, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<AuditTrailEntity>> GetRecentAsync(int count = 200, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<AuditTrailEntity>> GetByRuleIdAsync(long ruleId, int count = 50, CancellationToken cancellationToken = default);
}
