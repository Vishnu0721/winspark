using WinSpark.Domain.Models.Agents;
using WinSpark.Domain.Models.AI;

namespace WinSpark.Domain.Interfaces.Agents;

public interface IApplicationAgentManager
{
    IReadOnlyList<IApplicationAgent> GetAgents();
    IApplicationAgent? GetAgentForProcess(string processName);
    Task RegisterAgentAsync(IApplicationAgent agent, CancellationToken cancellationToken = default);
    Task<ApplicationAgentContext?> ExtractContextForActiveAppAsync(CancellationToken cancellationToken = default);
    Task<ApplicationAgentContext?> ExtractContextForProcessAsync(string processName, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<AgentRecommendation>> GetAllRecommendationsAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<DraftAutomationRule>> GetAllSuggestedAutomationsAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<RuleTemplate>> GetAllRuleTemplatesAsync(CancellationToken cancellationToken = default);
}
