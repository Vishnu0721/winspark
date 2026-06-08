using WinSpark.Domain.Interfaces.Automation;
using WinSpark.Domain.Models;

namespace WinSpark.Infrastructure.Automation;

public sealed class AutomationComponentRegistry : IAutomationComponentRegistry
{
    private readonly Dictionary<string, IAutomationTrigger> _triggers = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, IAutomationCondition> _conditions = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, IAutomationAction> _actions = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _lock = new();

    public IReadOnlyList<IAutomationTrigger> Triggers
    {
        get { lock (_lock) return _triggers.Values.ToList(); }
    }

    public IReadOnlyList<IAutomationCondition> Conditions
    {
        get { lock (_lock) return _conditions.Values.ToList(); }
    }

    public IReadOnlyList<IAutomationAction> Actions
    {
        get { lock (_lock) return _actions.Values.ToList(); }
    }

    public void RegisterTrigger(IAutomationTrigger trigger)
    {
        ArgumentNullException.ThrowIfNull(trigger);
        lock (_lock) _triggers[trigger.TypeId] = trigger;
    }

    public void RegisterCondition(IAutomationCondition condition)
    {
        ArgumentNullException.ThrowIfNull(condition);
        lock (_lock) _conditions[condition.TypeId] = condition;
    }

    public void RegisterAction(IAutomationAction action)
    {
        ArgumentNullException.ThrowIfNull(action);
        lock (_lock) _actions[action.TypeId] = action;
    }

    public IAutomationTrigger? GetTrigger(string typeId)
    {
        lock (_lock) return _triggers.TryGetValue(typeId, out var t) ? t : null;
    }

    public IAutomationCondition? GetCondition(string typeId)
    {
        lock (_lock) return _conditions.TryGetValue(typeId, out var c) ? c : null;
    }

    public IAutomationAction? GetAction(string typeId)
    {
        lock (_lock) return _actions.TryGetValue(typeId, out var a) ? a : null;
    }

    public IReadOnlyList<AutomationComponentDescriptor> GetTriggerDescriptors()
    {
        lock (_lock) return _triggers.Values.Select(t => t.Descriptor).OrderBy(d => d.DisplayName).ToList();
    }

    public IReadOnlyList<AutomationComponentDescriptor> GetConditionDescriptors()
    {
        lock (_lock) return _conditions.Values.Select(c => c.Descriptor).OrderBy(d => d.DisplayName).ToList();
    }

    public IReadOnlyList<AutomationComponentDescriptor> GetActionDescriptors()
    {
        lock (_lock) return _actions.Values.Select(a => a.Descriptor).OrderBy(d => d.DisplayName).ToList();
    }
}
