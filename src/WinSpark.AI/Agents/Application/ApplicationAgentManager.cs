using System.Text.Json;
using WinSpark.Domain.Interfaces.Agents;
using WinSpark.Domain.Interfaces.Engines;
using WinSpark.Domain.Interfaces.Repositories;
using WinSpark.Domain.Models.Agents;
using WinSpark.Domain.Models.AI;

namespace WinSpark.AI.Agents.Application;

public sealed class ApplicationAgentManager : IApplicationAgentManager
{
    private readonly List<IApplicationAgent> _agents = [];
    private readonly IWindowDiscoveryEngine _discoveryEngine;
    private readonly IAgentRecommendationRepository _recommendationRepository;
    private readonly IApplicationAgentRepository _agentRepository;

    public ApplicationAgentManager(
        IEnumerable<IApplicationAgent> agents,
        IWindowDiscoveryEngine discoveryEngine,
        IAgentRecommendationRepository recommendationRepository,
        IApplicationAgentRepository agentRepository)
    {
        _agents.AddRange(agents);
        _discoveryEngine = discoveryEngine;
        _recommendationRepository = recommendationRepository;
        _agentRepository = agentRepository;
    }

    public IReadOnlyList<IApplicationAgent> GetAgents() => _agents;

    public IApplicationAgent? GetAgentForProcess(string processName) =>
        _agents.FirstOrDefault(a => a.IsEnabled && a.SupportsProcess(processName));

    public async Task RegisterAgentAsync(IApplicationAgent agent, CancellationToken cancellationToken = default)
    {
        if (_agents.All(a => a.AgentId != agent.AgentId))
            _agents.Add(agent);

        await _agentRepository.UpsertAsync(new Domain.Entities.ApplicationAgentEntity
        {
            AgentId = agent.AgentId,
            DisplayName = agent.DisplayName,
            Version = agent.Version,
            PackageId = agent.AgentId,
            SupportedProcessesJson = JsonSerializer.Serialize(agent.SupportedProcessNames),
            CapabilitiesJson = JsonSerializer.Serialize(agent.Capabilities),
            IsEnabled = agent.IsEnabled,
            IsBuiltIn = true,
            InstalledAtUtc = DateTime.UtcNow,
            UpdatedAtUtc = DateTime.UtcNow
        }, cancellationToken).ConfigureAwait(false);
    }

    public async Task<ApplicationAgentContext?> ExtractContextForActiveAppAsync(CancellationToken cancellationToken = default)
    {
        var active = _discoveryEngine.CurrentSnapshot?.Windows.FirstOrDefault(w => w.IsActive);
        if (active is null)
            return null;

        return await ExtractContextForProcessAsync(active.ProcessName, cancellationToken).ConfigureAwait(false);
    }

    public async Task<ApplicationAgentContext?> ExtractContextForProcessAsync(string processName, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(processName))
            return null;

        var snapshot = _discoveryEngine.CurrentSnapshot;
        if (snapshot?.Windows.Any(w => w.ProcessName.Equals(processName, StringComparison.OrdinalIgnoreCase)) != true)
            return null;

        var agent = GetAgentForProcess(processName);
        return agent is null ? null : await agent.ExtractContextAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<AgentRecommendation>> GetAllRecommendationsAsync(CancellationToken cancellationToken = default)
    {
        var all = new List<AgentRecommendation>();
        foreach (var agent in _agents.Where(a => a.IsEnabled))
        {
            var recs = await agent.GetAgentRecommendationsAsync(cancellationToken).ConfigureAwait(false);
            all.AddRange(recs);

            foreach (var rec in recs)
            {
                await _recommendationRepository.InsertAsync(new Domain.Entities.AgentRecommendationEntity
                {
                    RecommendationId = rec.Id,
                    AgentId = rec.AgentId,
                    Category = rec.Category,
                    Title = rec.Title,
                    Description = rec.Description,
                    Confidence = rec.Confidence,
                    GeneratedAtUtc = rec.GeneratedAtUtc
                }, cancellationToken).ConfigureAwait(false);
            }
        }

        return all;
    }

    public async Task<IReadOnlyList<DraftAutomationRule>> GetAllSuggestedAutomationsAsync(CancellationToken cancellationToken = default)
    {
        var all = new List<DraftAutomationRule>();
        foreach (var agent in _agents.Where(a => a.IsEnabled))
            all.AddRange(await agent.GetSuggestedAutomationsAsync(cancellationToken).ConfigureAwait(false));
        return all;
    }

    public async Task<IReadOnlyList<RuleTemplate>> GetAllRuleTemplatesAsync(CancellationToken cancellationToken = default)
    {
        var all = new List<RuleTemplate>();
        foreach (var agent in _agents.Where(a => a.IsEnabled))
            all.AddRange(await agent.GetRuleTemplatesAsync(cancellationToken).ConfigureAwait(false));
        return all;
    }
}
