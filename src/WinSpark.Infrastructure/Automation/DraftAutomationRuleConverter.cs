using WinSpark.Domain.Models.AI;
using WinSpark.Domain.Models.Automation;

namespace WinSpark.Infrastructure.Automation;

public static class DraftAutomationRuleConverter
{
    public static AutomationRuleDefinition ToRuleDefinition(DraftAutomationRule draft, bool enabled = true) => new()
    {
        Name = draft.Name,
        Description = draft.Description,
        IsEnabled = enabled,
        Trigger = new AutomationTriggerDefinition
        {
            TypeId = draft.Trigger.TypeId,
            Parameters = new Dictionary<string, string>(draft.Trigger.Parameters, StringComparer.OrdinalIgnoreCase)
        },
        Conditions = draft.Conditions.Select(c => new AutomationConditionDefinition
        {
            TypeId = c.TypeId,
            Parameters = new Dictionary<string, string>(c.Parameters, StringComparer.OrdinalIgnoreCase)
        }).ToList(),
        Actions = draft.Actions.Select(a => new AutomationActionDefinition
        {
            TypeId = a.TypeId,
            Parameters = new Dictionary<string, string>(a.Parameters, StringComparer.OrdinalIgnoreCase)
        }).ToList()
    };
}
