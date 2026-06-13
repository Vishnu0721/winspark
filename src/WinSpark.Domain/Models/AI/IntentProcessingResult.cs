using WinSpark.Domain.Models.Automation;

namespace WinSpark.Domain.Models.AI;

public sealed class IntentProcessingResult
{
    public bool Success { get; init; }
    public string OriginalInput { get; init; } = string.Empty;
    public string InterpretedIntent { get; init; } = string.Empty;
    public string? ErrorMessage { get; init; }
    public bool RequiresUserApproval { get; init; } = true;
    public DraftAutomationRule? DraftRule { get; init; }
    public string? AiReasoning { get; init; }
}

public sealed class DraftAutomationRule
{
    public string Name { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public AutomationTriggerDefinition Trigger { get; init; } = new();
    public IReadOnlyList<AutomationConditionDefinition> Conditions { get; init; } = [];
    public IReadOnlyList<AutomationActionDefinition> Actions { get; init; } = [];
}
