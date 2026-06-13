using WinSpark.Domain.Entities;
using WinSpark.Domain.Models.Connectors;

namespace WinSpark.Domain.Interfaces.Repositories;

public interface IWhatsAppSelectorRepository
{
    Task<IReadOnlyList<WhatsAppSelectorRecord>> GetByPurposeAsync(string purpose, CancellationToken cancellationToken = default);
    Task UpsertAsync(WhatsAppSelectorRecord record, CancellationToken cancellationToken = default);
    Task RecordSuccessAsync(string selectorId, CancellationToken cancellationToken = default);
    Task RecordFailureAsync(string selectorId, CancellationToken cancellationToken = default);
    Task SeedDefaultsIfEmptyAsync(string whatsAppVersion, CancellationToken cancellationToken = default);
}
