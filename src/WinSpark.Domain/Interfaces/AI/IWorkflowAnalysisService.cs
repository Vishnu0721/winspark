using WinSpark.Domain.Models.AI;

namespace WinSpark.Domain.Interfaces.AI;

public interface IWorkflowAnalysisService
{
    Task<IReadOnlyList<WorkflowInsight>> AnalyzeRecentActivityAsync(int eventLimit = 100, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<WorkflowInsight>> GetStoredInsightsAsync(int limit = 20, CancellationToken cancellationToken = default);
}
