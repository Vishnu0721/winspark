using WinSpark.Domain.Entities;

namespace WinSpark.Domain.Interfaces.Repositories;

public interface IAgentMetricRepository
{
    Task InsertAsync(AgentMetricEntity metric, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<AgentMetricEntity>> GetByAgentAsync(string agentId, int limit = 100, CancellationToken cancellationToken = default);
    Task<IReadOnlyDictionary<string, double>> GetAggregatesAsync(string agentId, CancellationToken cancellationToken = default);
}
