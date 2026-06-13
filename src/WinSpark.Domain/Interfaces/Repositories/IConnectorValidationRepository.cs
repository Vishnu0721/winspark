using WinSpark.Domain.Entities;

namespace WinSpark.Domain.Interfaces.Repositories;

public interface IConnectorValidationRepository
{
    Task InsertAsync(ConnectorValidationResultEntity result, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<ConnectorValidationResultEntity>> GetRecentAsync(string? connectorId = null, int limit = 200, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<ConnectorValidationResultEntity>> GetByRunIdAsync(string runId, CancellationToken cancellationToken = default);
}
