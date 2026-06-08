namespace WinSpark.Domain.Interfaces.AI;

public interface IAgentManager
{
    IReadOnlyList<IAgent> GetAgents();
    Task RegisterAgentAsync(IAgent agent, CancellationToken cancellationToken = default);
    Task<string?> RouteToAgentAsync(string agentId, string input, CancellationToken cancellationToken = default);
}
