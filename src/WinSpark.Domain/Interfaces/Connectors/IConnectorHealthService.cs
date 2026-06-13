using WinSpark.Domain.Models.Connectors;

namespace WinSpark.Domain.Interfaces.Connectors;

public interface IConnectorHealthService
{
    Task<IReadOnlyList<ConnectorHealthStatus>> GetConnectorStatusesAsync(CancellationToken cancellationToken = default);
    Task RefreshAsync(CancellationToken cancellationToken = default);
}
