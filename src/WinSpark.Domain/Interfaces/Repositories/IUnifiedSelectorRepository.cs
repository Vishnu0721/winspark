using WinSpark.Domain.Models.Connectors;

namespace WinSpark.Domain.Interfaces.Repositories;

public interface IUnifiedSelectorRepository
{
    Task EnsureMigratedAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<UnifiedSelectorRecord>> GetOrderedAsync(string connectorId, string? purpose = null, CancellationToken cancellationToken = default);
    Task<UnifiedSelectorRecord> UpsertAsync(UnifiedSelectorRecord record, CancellationToken cancellationToken = default);
    Task RecordOutcomeAsync(string selectorId, bool success, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<UnifiedSelectorRecord>> GetSuggestedReplacementsAsync(string connectorId, string treeSnapshotJson, CancellationToken cancellationToken = default);
}
