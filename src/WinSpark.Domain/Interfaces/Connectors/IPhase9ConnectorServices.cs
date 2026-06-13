using WinSpark.Domain.Models.Connectors;

namespace WinSpark.Domain.Interfaces.Connectors;

public interface IInputDetectionService
{
    Task<InputDetectionResult> FindInputAsync(long windowHandle, string windowTitle, CancellationToken cancellationToken = default);
}

public interface IReadReliabilityEngine
{
    Task<ReadReliabilityDecision> GetAdaptiveStrategyOrderAsync(CancellationToken cancellationToken = default);
    Task RecordReadOutcomeAsync(string strategy, string? selectorId, bool success, double durationMs, CancellationToken cancellationToken = default);
}

public interface IReliabilityDashboardService
{
    Task<ReliabilityDashboardReport> GetDashboardAsync(CancellationToken cancellationToken = default);
}

public interface ICertificationHarnessService
{
    Task<ProductionCertificationReport> RunCertificationAsync(
        int runCount = 100,
        IProgress<int>? progress = null,
        CancellationToken cancellationToken = default);
    ProductionCertificationReport? GetLastReport();
}

public interface IReliabilityFailureClusterService
{
    string ClassifyFailure(string? testName, string? failureReason, double ocrConfidence, double verifyConfidence);
    IReadOnlyList<FailureReasonStat> GetTopClusters(int take = 5);
}
