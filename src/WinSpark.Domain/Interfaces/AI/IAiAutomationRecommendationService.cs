using WinSpark.Domain.Models.AI;

namespace WinSpark.Domain.Interfaces.AI;

public interface IAiAutomationRecommendationService
{
    Task<IReadOnlyList<AiAutomationRecommendation>> GenerateRecommendationsAsync(CancellationToken cancellationToken = default);
}

public sealed class AiAutomationRecommendation
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    public string Title { get; init; } = string.Empty;
    public string Explanation { get; init; } = string.Empty;
    public double Confidence { get; init; }
    public DraftAutomationRule? DraftRule { get; init; }
    public string? AiReasoning { get; init; }
}
