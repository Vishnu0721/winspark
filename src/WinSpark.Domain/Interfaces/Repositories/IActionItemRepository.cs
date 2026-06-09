using WinSpark.Domain.Entities;

namespace WinSpark.Domain.Interfaces.Repositories;

public interface IActionItemRepository
{
    Task<long> InsertAsync(ActionItemEntity actionItem, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<ActionItemEntity>> GetPendingAsync(int limit = 50, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<ActionItemEntity>> GetByAgentAsync(string agentId, int limit = 20, CancellationToken cancellationToken = default);
}
