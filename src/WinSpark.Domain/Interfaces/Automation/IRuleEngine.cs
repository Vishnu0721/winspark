using WinSpark.Domain.Models;
using WinSpark.Domain.Models.Automation;

namespace WinSpark.Domain.Interfaces.Automation;

public interface IRuleEngine
{
    event EventHandler<AutomationExecutionSummary>? RuleExecuted;

    bool IsRunning { get; }

    Task StartAsync(CancellationToken cancellationToken = default);
    Task StopAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<AutomationRuleDefinition>> GetRulesAsync(CancellationToken cancellationToken = default);
    Task<long> SaveRuleAsync(AutomationRuleDefinition rule, CancellationToken cancellationToken = default);
    Task DeleteRuleAsync(long ruleId, CancellationToken cancellationToken = default);
    Task SetRuleEnabledAsync(long ruleId, bool enabled, CancellationToken cancellationToken = default);
    Task EvaluateEventAsync(BusEvent busEvent, CancellationToken cancellationToken = default);
    Task<AutomationExecutionSummary?> ExecuteRuleByIdAsync(long ruleId, AutomationContext context, CancellationToken cancellationToken = default);
}
