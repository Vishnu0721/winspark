using WinSpark.Domain.Entities;

namespace WinSpark.Domain.Interfaces.Repositories;

public interface IAIMemoryRepository
{
    Task<long> UpsertAsync(AIMemoryEntity memory, CancellationToken cancellationToken = default);
    Task<AIMemoryEntity?> GetByKindAndKeyAsync(string memoryKind, string key, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<AIMemoryEntity>> GetByKindAsync(string memoryKind, int limit = 50, CancellationToken cancellationToken = default);
}
