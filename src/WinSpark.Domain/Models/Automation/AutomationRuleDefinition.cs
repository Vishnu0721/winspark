namespace WinSpark.Domain.Models.Automation;

public sealed class AutomationRuleDefinition
{
    public long Id { get; init; }
    public string Name { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public bool IsEnabled { get; init; } = true;
    public AutomationTriggerDefinition Trigger { get; init; } = new();
    public IReadOnlyList<AutomationConditionDefinition> Conditions { get; init; } = [];
    public IReadOnlyList<AutomationActionDefinition> Actions { get; init; } = [];
}

public sealed class AutomationTriggerDefinition
{
    public string TypeId { get; init; } = string.Empty;
    public Dictionary<string, string> Parameters { get; init; } = new(StringComparer.OrdinalIgnoreCase);
}

public sealed class AutomationConditionDefinition
{
    public string TypeId { get; init; } = string.Empty;
    public Dictionary<string, string> Parameters { get; init; } = new(StringComparer.OrdinalIgnoreCase);
}

public sealed class AutomationActionDefinition
{
    public string TypeId { get; init; } = string.Empty;
    public Dictionary<string, string> Parameters { get; init; } = new(StringComparer.OrdinalIgnoreCase);
}
