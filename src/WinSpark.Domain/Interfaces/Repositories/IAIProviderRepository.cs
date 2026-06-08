using WinSpark.Domain.Entities;

namespace WinSpark.Domain.Interfaces.Repositories;

public interface IAIProviderRepository
{
    Task<long> UpsertAsync(AIProviderEntity provider, CancellationToken cancellationToken = default);
    Task<AIProviderEntity?> GetByProviderIdAsync(string providerId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<AIProviderEntity>> GetAllAsync(CancellationToken cancellationToken = default);
    Task<AIProviderEntity?> GetPrimaryAsync(CancellationToken cancellationToken = default);
}
