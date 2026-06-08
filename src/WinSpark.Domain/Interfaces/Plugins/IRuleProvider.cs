using WinSpark.Domain.Models.Automation;

namespace WinSpark.Domain.Interfaces.Plugins;

public interface IRuleProvider : IApplicationPlugin
{
    IReadOnlyList<AutomationRuleDefinition> GetSuggestedRules();
    Task<IReadOnlyList<AutomationRuleDefinition>> GetRulesForProcessAsync(string processName, CancellationToken cancellationToken = default);
}
