using WinSpark.Domain.Models.Automation;

namespace WinSpark.Domain.Interfaces.AI;

/// <summary>
/// Phase-3 extension point. No implementation in Phase-2.
/// </summary>
public interface IRecommendationEngine
{
    string EngineId { get; }
    Task<IReadOnlyList<string>> GetRecommendationsAsync(AutomationContext context, CancellationToken cancellationToken = default);
}
