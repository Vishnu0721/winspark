using WinSpark.Domain.Models.Automation;

namespace WinSpark.Domain.Interfaces.Automation;

public interface IAutomationEngine
{
    event EventHandler<AutomationExecutionSummary>? RuleExecuted;

    Task<AutomationExecutionSummary> ExecuteRuleAsync(AutomationRuleDefinition rule, AutomationContext context, CancellationToken cancellationToken = default);
    Task<AutomationActionResult> ExecuteActionAsync(AutomationContext context, AutomationActionDefinition action, CancellationToken cancellationToken = default);
}

public sealed class AutomationExecutionSummary
{
    public long RuleId { get; init; }
    public string RuleName { get; init; } = string.Empty;
    public bool Success { get; init; }
    public IReadOnlyList<AutomationActionResult> ActionResults { get; init; } = [];
    public DateTime ExecutedAtUtc { get; init; } = DateTime.UtcNow;
}
