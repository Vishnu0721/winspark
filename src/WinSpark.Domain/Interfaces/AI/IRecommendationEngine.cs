using WinSpark.Domain.Models.AI;
using WinSpark.Domain.Models.Automation;

namespace WinSpark.Domain.Interfaces.AI;

public interface IRecommendationEngine
{
    string EngineId { get; }
    Task<IReadOnlyList<RecommendationItem>> GetRecommendationsAsync(AutomationContext? context = null, CancellationToken cancellationToken = default);
    Task DismissRecommendationAsync(string recommendationId, CancellationToken cancellationToken = default);
}
