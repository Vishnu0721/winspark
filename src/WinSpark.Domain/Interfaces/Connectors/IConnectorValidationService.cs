using WinSpark.Domain.Models.Connectors;

namespace WinSpark.Domain.Interfaces.Connectors;

public interface IConnectorValidationService
{
    Task<IReadOnlyList<ConnectorValidationRunResult>> RunWhatsAppHarnessAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<ConnectorValidationRunResult>> RunWhatsAppHarnessAsync(string? userApprovedTestMessage, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<ConnectorValidationRunResult>> GetLastHarnessRunAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<ConnectorValidationSummary>> GetValidationSummariesAsync(CancellationToken cancellationToken = default);
    Task<ProductionHarnessReport> RunWhatsAppProductionHarnessAsync(int runCount = 20, CancellationToken cancellationToken = default);
    string? GetLastRunId();
}
