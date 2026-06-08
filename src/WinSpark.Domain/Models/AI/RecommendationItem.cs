using WinSpark.Domain.Enums;

namespace WinSpark.Domain.Models.AI;

public sealed class RecommendationItem
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    public RecommendationCategory Category { get; init; }
    public string Title { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public double Confidence { get; init; }
    public string? SuggestedRuleJson { get; init; }
    public DateTime GeneratedAtUtc { get; init; } = DateTime.UtcNow;
}
