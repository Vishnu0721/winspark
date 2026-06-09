namespace WinSpark.Domain.Entities;

public sealed class AgentRecommendationEntity
{
    public long Id { get; set; }
    public string RecommendationId { get; set; } = string.Empty;
    public string AgentId { get; set; } = string.Empty;
    public string Category { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public double Confidence { get; set; }
    public bool IsDismissed { get; set; }
    public DateTime GeneratedAtUtc { get; set; }
}
