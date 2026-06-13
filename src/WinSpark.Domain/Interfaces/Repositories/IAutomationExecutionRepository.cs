using WinSpark.Domain.Entities;

namespace WinSpark.Domain.Interfaces.Repositories;

public interface IAutomationExecutionRepository
{
    Task<long> InsertAsync(AutomationExecutionEntity execution, CancellationToken cancellationToken = default);
    Task UpdateAsync(AutomationExecutionEntity execution, CancellationToken cancellationToken = default);
    Task<AutomationExecutionEntity?> GetByExecutionIdAsync(string executionId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<AutomationExecutionEntity>> GetRecentAsync(int limit = 50, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<AutomationExecutionEntity>> GetByRuleIdAsync(long ruleId, int limit = 20, CancellationToken cancellationToken = default);
}
