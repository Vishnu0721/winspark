using WinSpark.Domain.Models.Agents;

namespace WinSpark.Domain.Interfaces.Agents;

public interface IAgentHealthMonitoring
{
    Task<IReadOnlyList<ApplicationAgentHealthStatus>> CheckAllAgentsAsync(CancellationToken cancellationToken = default);
    Task RecordMetricAsync(string agentId, string metricName, double value, CancellationToken cancellationToken = default);
    Task<IReadOnlyDictionary<string, double>> GetAgentMetricsAsync(string agentId, CancellationToken cancellationToken = default);
}
