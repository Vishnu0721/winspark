using WinSpark.Domain.Entities;

namespace WinSpark.Domain.Interfaces.Repositories;

public interface IAutomationRuleRepository
{
    Task<long> InsertAsync(AutomationRuleEntity rule, CancellationToken cancellationToken = default);
    Task UpdateAsync(AutomationRuleEntity rule, CancellationToken cancellationToken = default);
    Task DeleteAsync(long id, CancellationToken cancellationToken = default);
    Task<AutomationRuleEntity?> GetByIdAsync(long id, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<AutomationRuleEntity>> GetAllAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<AutomationRuleEntity>> GetEnabledAsync(CancellationToken cancellationToken = default);
    Task SetEnabledAsync(long id, bool enabled, CancellationToken cancellationToken = default);
}
