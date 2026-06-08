using WinSpark.Domain.Enums;
using WinSpark.Domain.Models.Automation;

namespace WinSpark.Domain.Interfaces.Automation;

public interface IAutomationSafetyPolicy
{
    AutomationSafetyLevel GetActionLevel(string actionTypeId);
    Task<AutomationSafetyDecision> EvaluateActionAsync(AutomationActionDefinition action, AutomationContext context, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<string>> GetAllowlistedActionsAsync(CancellationToken cancellationToken = default);
    Task SetAllowlistedActionsAsync(IReadOnlyList<string> actionTypeIds, CancellationToken cancellationToken = default);
    Task<bool> GetRequireDangerousConfirmationAsync(CancellationToken cancellationToken = default);
    Task SetRequireDangerousConfirmationAsync(bool required, CancellationToken cancellationToken = default);
}

public sealed class AutomationSafetyDecision
{
    public bool IsAllowed { get; init; }
    public bool RequiresConfirmation { get; init; }
    public AutomationSafetyLevel Level { get; init; }
    public string? DenialReason { get; init; }

    public static AutomationSafetyDecision Allow(AutomationSafetyLevel level, bool requiresConfirmation = false) => new()
    {
        IsAllowed = true,
        Level = level,
        RequiresConfirmation = requiresConfirmation
    };

    public static AutomationSafetyDecision Deny(string reason, AutomationSafetyLevel level) => new()
    {
        IsAllowed = false,
        Level = level,
        DenialReason = reason
    };
}
