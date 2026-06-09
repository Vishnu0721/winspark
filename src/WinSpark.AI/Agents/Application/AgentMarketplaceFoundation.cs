using WinSpark.Domain.Interfaces.Agents;
using WinSpark.Domain.Models.Agents;

namespace WinSpark.AI.Agents.Application;

/// <summary>
/// Foundation for future agent marketplace: packages, metadata, versioning, install/upgrade.
/// </summary>
public sealed class AgentMarketplaceFoundation
{
    private readonly IAgentRegistry _registry;
    private readonly IApplicationAgentManager _agentManager;

    public AgentMarketplaceFoundation(IAgentRegistry registry, IApplicationAgentManager agentManager)
    {
        _registry = registry;
        _agentManager = agentManager;
    }

    public async Task InitializeBuiltInPackagesAsync(CancellationToken cancellationToken = default)
    {
        foreach (var agent in _agentManager.GetAgents())
        {
            await _registry.RegisterPackageAsync(new AgentPackageMetadata
            {
                PackageId = $"winspark.builtin.{agent.AgentId}",
                AgentId = agent.AgentId,
                DisplayName = agent.DisplayName,
                Version = agent.Version,
                Author = "winSpark",
                Description = agent.Description,
                SupportedProcessNames = agent.SupportedProcessNames,
                IsBuiltIn = true,
                InstalledAtUtc = DateTime.UtcNow
            }, cancellationToken).ConfigureAwait(false);
        }
    }

    public Task<bool> CanInstallPackageAsync(AgentPackageMetadata metadata, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(metadata.AgentId) || string.IsNullOrWhiteSpace(metadata.Version))
            return Task.FromResult(false);
        return Task.FromResult(true);
    }

    public Task<bool> CanUpgradePackageAsync(string agentId, string newVersion, CancellationToken cancellationToken = default)
    {
        var installed = _registry.GetInstalledPackages().FirstOrDefault(p => p.AgentId == agentId);
        if (installed is null)
            return Task.FromResult(false);
        return Task.FromResult(string.Compare(newVersion, installed.Version, StringComparison.Ordinal) > 0);
    }
}
