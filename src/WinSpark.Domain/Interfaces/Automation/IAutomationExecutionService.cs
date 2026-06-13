using WinSpark.Domain.Entities;
using WinSpark.Domain.Models.Automation;

namespace WinSpark.Domain.Interfaces.Automation;

public interface IAutomationExecutionService
{
    Task<AutomationExecutionEntity> ExecuteApprovedRuleAsync(
        long ruleId,
        string ruleName,
        string source,
        AutomationContext context,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<AutomationExecutionEntity>> GetRecentExecutionsAsync(int limit = 50, CancellationToken cancellationToken = default);
}
