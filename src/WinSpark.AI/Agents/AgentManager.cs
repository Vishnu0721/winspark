using WinSpark.Domain.Interfaces.AI;

namespace WinSpark.AI.Agents;

public sealed class AgentManager : IAgentManager
{
    private readonly List<IAgent> _agents = [];

    public AgentManager(IEnumerable<IAgent> agents)
    {
        _agents.AddRange(agents);
    }

    public IReadOnlyList<IAgent> GetAgents() => _agents;

    public Task RegisterAgentAsync(IAgent agent, CancellationToken cancellationToken = default)
    {
        if (_agents.All(a => a.AgentId != agent.AgentId))
            _agents.Add(agent);
        return Task.CompletedTask;
    }

    public async Task<string?> RouteToAgentAsync(string agentId, string input, CancellationToken cancellationToken = default)
    {
        var agent = _agents.FirstOrDefault(a => a.AgentId.Equals(agentId, StringComparison.OrdinalIgnoreCase) && a.IsEnabled);
        return agent is null ? null : await agent.ProcessAsync(input, cancellationToken).ConfigureAwait(false);
    }
}
