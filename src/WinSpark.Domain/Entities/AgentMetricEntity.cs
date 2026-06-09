namespace WinSpark.Domain.Entities;

public sealed class AgentMetricEntity
{
    public long Id { get; set; }
    public string AgentId { get; set; } = string.Empty;
    public string MetricName { get; set; } = string.Empty;
    public double MetricValue { get; set; }
    public DateTime RecordedAtUtc { get; set; }
}
