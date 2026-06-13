using WinSpark.Domain.Entities;

namespace WinSpark.Domain.Interfaces.Repositories;

public interface IAutomationFeedbackRepository
{
    Task<long> InsertAsync(AutomationFeedbackEntity feedback, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<AutomationFeedbackEntity>> GetRecentAsync(int limit = 100, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<AutomationFeedbackEntity>> GetByTypeAsync(string feedbackType, int limit = 50, CancellationToken cancellationToken = default);
}
