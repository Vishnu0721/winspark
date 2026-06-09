using WinSpark.Domain.Entities;

namespace WinSpark.Domain.Interfaces.Repositories;

public interface ICommunicationRecommendationRepository
{
    Task<long> InsertAsync(CommunicationRecommendationEntity recommendation, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<CommunicationRecommendationEntity>> GetActiveAsync(int limit = 50, CancellationToken cancellationToken = default);
    Task DismissAsync(string recommendationId, CancellationToken cancellationToken = default);
}
