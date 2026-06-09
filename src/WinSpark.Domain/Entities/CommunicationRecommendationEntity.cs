namespace WinSpark.Domain.Entities;

public sealed class CommunicationRecommendationEntity
{
    public long Id { get; init; }
    public string RecommendationId { get; init; } = string.Empty;
    public string AgentId { get; init; } = string.Empty;
    public string Category { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public double Confidence { get; init; }
    public bool IsDismissed { get; init; }
    public DateTime GeneratedAtUtc { get; init; } = DateTime.UtcNow;
}
