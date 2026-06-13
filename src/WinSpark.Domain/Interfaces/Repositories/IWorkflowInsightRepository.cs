using WinSpark.Domain.Entities;

namespace WinSpark.Domain.Interfaces.Repositories;

public interface IWorkflowInsightRepository
{
    Task<long> UpsertAsync(WorkflowInsightEntity insight, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<WorkflowInsightEntity>> GetRecentAsync(int limit = 20, CancellationToken cancellationToken = default);
}
