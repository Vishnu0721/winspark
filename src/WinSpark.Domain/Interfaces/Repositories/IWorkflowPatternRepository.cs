using WinSpark.Domain.Entities;

namespace WinSpark.Domain.Interfaces.Repositories;

public interface IWorkflowPatternRepository
{
    Task InsertAsync(WorkflowPatternEntity pattern, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<WorkflowPatternEntity>> GetRecentAsync(int limit = 200, CancellationToken cancellationToken = default);
    Task PruneOlderThanAsync(DateTime cutoffUtc, CancellationToken cancellationToken = default);
}
