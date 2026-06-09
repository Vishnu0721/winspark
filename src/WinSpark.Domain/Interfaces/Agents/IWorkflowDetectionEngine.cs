using WinSpark.Domain.Models.Agents;

namespace WinSpark.Domain.Interfaces.Agents;

public interface IWorkflowDetectionEngine
{
    Task RecordStepAsync(string processName, string? windowTitle = null, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<DetectedWorkflow>> DetectWorkflowsAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<DetectedWorkflow>> GetRecentWorkflowsAsync(int limit = 20, CancellationToken cancellationToken = default);
}
