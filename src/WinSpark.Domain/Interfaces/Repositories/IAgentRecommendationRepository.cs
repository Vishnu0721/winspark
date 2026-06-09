using WinSpark.Domain.Entities;

namespace WinSpark.Domain.Interfaces.Repositories;

public interface IAgentRecommendationRepository
{
    Task<long> InsertAsync(AgentRecommendationEntity recommendation, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<AgentRecommendationEntity>> GetActiveAsync(string? agentId = null, int limit = 50, CancellationToken cancellationToken = default);
    Task DismissAsync(string recommendationId, CancellationToken cancellationToken = default);
}
