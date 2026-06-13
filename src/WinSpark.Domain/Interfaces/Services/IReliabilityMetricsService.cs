using WinSpark.Domain.Models.Connectors;

namespace WinSpark.Domain.Interfaces.Services;

public interface IReliabilityMetricsService
{
    Task<ReliabilityHealthReport> GetHealthReportAsync(CancellationToken cancellationToken = default);
    Task RecordConnectorFailureAsync(string connectorId, string reason, CancellationToken cancellationToken = default);
    Task RecordVerificationFailureAsync(string executionId, string reason, CancellationToken cancellationToken = default);
}
