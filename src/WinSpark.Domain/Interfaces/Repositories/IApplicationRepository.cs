using WinSpark.Domain.Entities;

namespace WinSpark.Domain.Interfaces.Repositories;

public interface IApplicationRepository
{
    Task<ApplicationEntity?> GetByProcessNameAsync(string processName, CancellationToken cancellationToken = default);
    Task<long> UpsertAsync(ApplicationEntity application, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<ApplicationEntity>> GetAllAsync(CancellationToken cancellationToken = default);
}
