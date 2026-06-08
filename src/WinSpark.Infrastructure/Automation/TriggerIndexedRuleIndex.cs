using WinSpark.Domain.Interfaces.Automation;
using WinSpark.Domain.Models.Automation;

namespace WinSpark.Infrastructure.Automation;

public sealed class TriggerIndexedRuleIndex : IRuleIndex
{
    private readonly object _lock = new();
    private Dictionary<string, List<AutomationRuleDefinition>> _byTrigger = new(StringComparer.OrdinalIgnoreCase);
    private List<AutomationRuleDefinition> _allEnabled = [];

    public void Rebuild(IReadOnlyList<AutomationRuleDefinition> rules)
    {
        var enabled = rules.Where(r => r.IsEnabled).ToList();
        var index = new Dictionary<string, List<AutomationRuleDefinition>>(StringComparer.OrdinalIgnoreCase);

        foreach (var rule in enabled)
        {
            var triggerId = rule.Trigger.TypeId;
            if (!index.TryGetValue(triggerId, out var list))
            {
                list = [];
                index[triggerId] = list;
            }
            list.Add(rule);
        }

        lock (_lock)
        {
            _byTrigger = index;
            _allEnabled = enabled;
        }
    }

    public IReadOnlyList<AutomationRuleDefinition> GetRulesForTrigger(string triggerTypeId)
    {
        lock (_lock)
        {
            return _byTrigger.TryGetValue(triggerTypeId, out var list)
                ? list.ToList()
                : [];
        }
    }

    public IReadOnlyList<AutomationRuleDefinition> GetAllEnabled()
    {
        lock (_lock) return _allEnabled.ToList();
    }

    public void Invalidate()
    {
        lock (_lock)
        {
            _byTrigger.Clear();
            _allEnabled.Clear();
        }
    }
}
