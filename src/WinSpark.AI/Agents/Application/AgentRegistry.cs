using System.Text.Json;
using WinSpark.Domain.Interfaces.Agents;
using WinSpark.Domain.Interfaces.Repositories;
using WinSpark.Domain.Models.Agents;
using WinSpark.Domain.Utilities;

namespace WinSpark.AI.Agents.Application;

public sealed class AgentRegistry : IAgentRegistry
{
    private readonly IApplicationAgentRepository _agentRepository;
    private readonly List<AgentPackageMetadata> _packages = [];

    public AgentRegistry(IApplicationAgentRepository agentRepository) => _agentRepository = agentRepository;

    public IReadOnlyList<AgentPackageMetadata> GetInstalledPackages() => _packages;

    public async Task RegisterPackageAsync(AgentPackageMetadata metadata, CancellationToken cancellationToken = default)
    {
        if (_packages.All(p => p.AgentId != metadata.AgentId))
            _packages.Add(metadata);

        await _agentRepository.UpsertAsync(new Domain.Entities.ApplicationAgentEntity
        {
            AgentId = metadata.AgentId,
            DisplayName = metadata.DisplayName,
            Version = metadata.Version,
            PackageId = metadata.PackageId,
            SupportedProcessesJson = JsonSerializer.Serialize(metadata.SupportedProcessNames),
            IsEnabled = true,
            IsBuiltIn = metadata.IsBuiltIn,
            InstalledAtUtc = metadata.InstalledAtUtc,
            UpdatedAtUtc = DateTime.UtcNow
        }, cancellationToken).ConfigureAwait(false);
    }

    public async Task<AgentPackageMetadata?> GetPackageAsync(string agentId, CancellationToken cancellationToken = default)
    {
        var local = _packages.FirstOrDefault(p => p.AgentId == agentId);
        if (local is not null)
            return local;

        var entity = await _agentRepository.GetByAgentIdAsync(agentId, cancellationToken).ConfigureAwait(false);
        if (entity is null)
            return null;

        return new AgentPackageMetadata
        {
            PackageId = entity.PackageId,
            AgentId = entity.AgentId,
            DisplayName = entity.DisplayName,
            Version = entity.Version,
            SupportedProcessNames = JsonStringListParser.Parse(entity.SupportedProcessesJson),
            InstalledAtUtc = entity.InstalledAtUtc,
            IsBuiltIn = entity.IsBuiltIn
        };
    }

    public async Task<bool> IsInstalledAsync(string agentId, CancellationToken cancellationToken = default) =>
        _packages.Any(p => p.AgentId == agentId) ||
        await _agentRepository.GetByAgentIdAsync(agentId, cancellationToken).ConfigureAwait(false) is not null;
}
