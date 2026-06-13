using WinSpark.Domain.Entities;

namespace WinSpark.Domain.Interfaces.Repositories;

public interface IAutomationTimelineRepository
{
    Task<long> InsertAsync(AutomationTimelineEntity entry, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<AutomationTimelineEntity>> GetRecentAsync(int limit = 100, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<AutomationTimelineEntity>> GetByExecutionIdAsync(string executionId, CancellationToken cancellationToken = default);
}
