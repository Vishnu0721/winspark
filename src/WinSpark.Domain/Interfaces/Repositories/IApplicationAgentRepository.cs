using WinSpark.Domain.Entities;

namespace WinSpark.Domain.Interfaces.Repositories;

public interface IApplicationAgentRepository
{
    Task<long> UpsertAsync(ApplicationAgentEntity agent, CancellationToken cancellationToken = default);
    Task<ApplicationAgentEntity?> GetByAgentIdAsync(string agentId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<ApplicationAgentEntity>> GetAllAsync(CancellationToken cancellationToken = default);
}
