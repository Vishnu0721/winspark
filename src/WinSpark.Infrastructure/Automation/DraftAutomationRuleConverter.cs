using WinSpark.Domain.Constants;
using WinSpark.Domain.Models.AI;
using WinSpark.Domain.Models.Automation;

namespace WinSpark.Infrastructure.Automation;

public static class DraftAutomationRuleConverter
{
    public static AutomationRuleDefinition ToRuleDefinition(DraftAutomationRule draft, bool enabled = true)
    {
        var conditions = draft.Conditions.Select(c => new AutomationConditionDefinition
        {
            TypeId = c.TypeId,
            Parameters = new Dictionary<string, string>(c.Parameters, StringComparer.OrdinalIgnoreCase)
        }).ToList();

        if (draft.Trigger.Parameters.TryGetValue("processName", out var processName) &&
            !string.IsNullOrWhiteSpace(processName) &&
            !conditions.Any(c => c.TypeId is AutomationTypeIds.ConditionProcessNameEquals or AutomationTypeIds.ConditionProcessNameContains))
        {
            conditions.Add(new AutomationConditionDefinition
            {
                TypeId = AutomationTypeIds.ConditionProcessNameContains,
                Parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["text"] = processName }
            });
        }

        return new AutomationRuleDefinition
    {
        Name = draft.Name,
        Description = draft.Description,
        IsEnabled = enabled,
        Trigger = new AutomationTriggerDefinition
        {
            TypeId = draft.Trigger.TypeId,
            Parameters = new Dictionary<string, string>(draft.Trigger.Parameters, StringComparer.OrdinalIgnoreCase)
        },
        Conditions = conditions,
        Actions = draft.Actions.Select(a => new AutomationActionDefinition
        {
            TypeId = a.TypeId,
            Parameters = new Dictionary<string, string>(a.Parameters, StringComparer.OrdinalIgnoreCase)
        }).ToList()
    };
    }
}
