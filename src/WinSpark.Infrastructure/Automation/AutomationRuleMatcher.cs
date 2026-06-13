using WinSpark.AI.Agents.Communication;
using WinSpark.Domain.Models.Automation;

namespace WinSpark.Infrastructure.Automation;

internal static class AutomationRuleMatcher
{
    public static bool MatchesTriggerParameters(AutomationTriggerDefinition trigger, AutomationContext context)
    {
        if (trigger.Parameters.TryGetValue("processName", out var processName) &&
            !string.IsNullOrWhiteSpace(processName) &&
            !context.ProcessName.Contains(processName, StringComparison.OrdinalIgnoreCase))
            return false;

        if (trigger.Parameters.TryGetValue("title", out var title) &&
            !string.IsNullOrWhiteSpace(title) &&
            !context.WindowTitle.Contains(title, StringComparison.OrdinalIgnoreCase))
            return false;

        return true;
    }

    public static bool PassesUnreadGate(AutomationRuleDefinition rule, AutomationContext context)
    {
        if (!RuleImpliesUnread(rule))
            return true;

        return CommunicationWindowParser.ExtractUnreadCount(context.WindowTitle) > 0;
    }

    private static bool RuleImpliesUnread(AutomationRuleDefinition rule)
    {
        if (rule.Name.Contains("unread", StringComparison.OrdinalIgnoreCase))
            return true;

        foreach (var action in rule.Actions)
        {
            if (action.Parameters.TryGetValue("message", out var msg) &&
                msg.Contains("unread", StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }
}
