using WinSpark.Domain.Models.Agents;

namespace WinSpark.Domain.Interfaces.Agents;

public interface IAgentRegistry
{
    IReadOnlyList<AgentPackageMetadata> GetInstalledPackages();
    Task RegisterPackageAsync(AgentPackageMetadata metadata, CancellationToken cancellationToken = default);
    Task<AgentPackageMetadata?> GetPackageAsync(string agentId, CancellationToken cancellationToken = default);
    Task<bool> IsInstalledAsync(string agentId, CancellationToken cancellationToken = default);
}
