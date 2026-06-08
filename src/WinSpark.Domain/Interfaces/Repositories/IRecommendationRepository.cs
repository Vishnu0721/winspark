using WinSpark.Domain.Entities;

namespace WinSpark.Domain.Interfaces.Repositories;

public interface IRecommendationRepository
{
    Task<long> InsertAsync(RecommendationEntity recommendation, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<RecommendationEntity>> GetActiveAsync(int limit = 50, CancellationToken cancellationToken = default);
    Task DismissAsync(string recommendationId, CancellationToken cancellationToken = default);
    Task AcceptAsync(string recommendationId, CancellationToken cancellationToken = default);
}
