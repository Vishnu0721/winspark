using WinSpark.Domain.Entities;

namespace WinSpark.Domain.Interfaces.Repositories;

public interface ICommunicationContextRepository
{
    Task<long> InsertAsync(CommunicationContextEntity context, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<CommunicationContextEntity>> GetRecentAsync(int limit = 50, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<CommunicationContextEntity>> GetByAgentAsync(string agentId, int limit = 20, CancellationToken cancellationToken = default);
}
