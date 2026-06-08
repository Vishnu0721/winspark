using WinSpark.Domain.Entities;

namespace WinSpark.Domain.Interfaces.Repositories;

public interface IApplicationProfileRepository
{
    Task<long> UpsertAsync(ApplicationProfileEntity profile, CancellationToken cancellationToken = default);
    Task<ApplicationProfileEntity?> GetByProcessNameAsync(string processName, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<ApplicationProfileEntity>> GetAllAsync(CancellationToken cancellationToken = default);
}
