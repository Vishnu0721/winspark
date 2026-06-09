using WinSpark.Domain.Interfaces.AI;
using WinSpark.Domain.Models.Agents;
using WinSpark.Domain.Models.AI;

namespace WinSpark.Domain.Interfaces.Agents;

public interface IApplicationAgent : IAgent
{
    string Version { get; }
    AgentCapabilities Capabilities { get; }
    IReadOnlyList<string> SupportedProcessNames { get; }
    bool SupportsProcess(string processName);
    Task<ApplicationAgentContext> ExtractContextAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<AgentRecommendation>> GetAgentRecommendationsAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<DraftAutomationRule>> GetSuggestedAutomationsAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<RuleTemplate>> GetRuleTemplatesAsync(CancellationToken cancellationToken = default);
    Task<ApplicationAgentHealthStatus> GetAgentHealthAsync(CancellationToken cancellationToken = default);
}
