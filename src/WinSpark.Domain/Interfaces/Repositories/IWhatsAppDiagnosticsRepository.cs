using WinSpark.Domain.Entities;

namespace WinSpark.Domain.Interfaces.Repositories;

public interface IWhatsAppDiagnosticsRepository
{
    Task InsertAsync(WhatsAppDiagnosticEntity entity, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<WhatsAppDiagnosticEntity>> GetRecentAsync(int limit = 50, CancellationToken cancellationToken = default);
}
