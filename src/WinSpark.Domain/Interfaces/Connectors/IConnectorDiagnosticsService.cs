using WinSpark.Domain.Models.Connectors;

namespace WinSpark.Domain.Interfaces.Connectors;

public interface IConnectorDiagnosticsService
{
    Task<ConnectorDiagnosticNode?> CaptureTreeAsync(string connectorId, CancellationToken cancellationToken = default);
    Task<bool> HighlightControlAsync(string connectorId, UiControlSelector selector, CancellationToken cancellationToken = default);
}
