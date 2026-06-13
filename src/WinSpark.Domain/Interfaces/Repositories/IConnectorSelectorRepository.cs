using WinSpark.Domain.Entities;

namespace WinSpark.Domain.Interfaces.Repositories;

public interface IConnectorSelectorRepository
{
    Task UpsertAsync(ConnectorSelectorEntity selector, CancellationToken cancellationToken = default);
    Task<ConnectorSelectorEntity?> GetBySelectorIdAsync(string selectorId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<ConnectorSelectorEntity>> GetByConnectorIdAsync(string connectorId, CancellationToken cancellationToken = default);
}
