using WinSpark.Domain.Models.Automation;

namespace WinSpark.Domain.Interfaces.Automation;

public interface IRuleIndex
{
    void Rebuild(IReadOnlyList<AutomationRuleDefinition> rules);
    IReadOnlyList<AutomationRuleDefinition> GetRulesForTrigger(string triggerTypeId);
    IReadOnlyList<AutomationRuleDefinition> GetAllEnabled();
    void Invalidate();
}
