using WinSpark.Domain.Interfaces.Agents;
using WinSpark.Domain.Interfaces.Repositories;
using WinSpark.Domain.Models.Agents;

namespace WinSpark.AI.Agents.Application;

public sealed class AgentHealthMonitoring : IAgentHealthMonitoring
{
    private readonly IApplicationAgentManager _agentManager;
    private readonly IAgentMetricRepository _metricRepository;

    public AgentHealthMonitoring(IApplicationAgentManager agentManager, IAgentMetricRepository metricRepository)
    {
        _agentManager = agentManager;
        _metricRepository = metricRepository;
    }

    public async Task<IReadOnlyList<ApplicationAgentHealthStatus>> CheckAllAgentsAsync(CancellationToken cancellationToken = default)
    {
        var results = new List<ApplicationAgentHealthStatus>();
        foreach (var agent in _agentManager.GetAgents())
        {
            var health = await agent.GetAgentHealthAsync(cancellationToken).ConfigureAwait(false);
            results.Add(health);
            await RecordMetricAsync(agent.AgentId, "health.latency_ms", health.Latency?.TotalMilliseconds ?? 0, cancellationToken).ConfigureAwait(false);
        }
        return results;
    }

    public Task RecordMetricAsync(string agentId, string metricName, double value, CancellationToken cancellationToken = default) =>
        _metricRepository.InsertAsync(new Domain.Entities.AgentMetricEntity
        {
            AgentId = agentId,
            MetricName = metricName,
            MetricValue = value,
            RecordedAtUtc = DateTime.UtcNow
        }, cancellationToken);

    public Task<IReadOnlyDictionary<string, double>> GetAgentMetricsAsync(string agentId, CancellationToken cancellationToken = default) =>
        _metricRepository.GetAggregatesAsync(agentId, cancellationToken);
}
