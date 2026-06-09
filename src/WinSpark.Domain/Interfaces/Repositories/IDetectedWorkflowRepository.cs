using WinSpark.Domain.Entities;

namespace WinSpark.Domain.Interfaces.Repositories;

public interface IDetectedWorkflowRepository
{
    Task<long> UpsertAsync(DetectedWorkflowEntity workflow, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<DetectedWorkflowEntity>> GetRecentAsync(int limit = 20, CancellationToken cancellationToken = default);
    Task<DetectedWorkflowEntity?> GetByWorkflowIdAsync(string workflowId, CancellationToken cancellationToken = default);
}
