using WinSpark.Domain.Models.Application;

namespace WinSpark.Domain.Interfaces.Engines;

public interface IApplicationStateEngine
{
    Task<ApplicationStateSnapshot?> CaptureStateAsync(string appName, CancellationToken cancellationToken = default);
    Task<ApplicationStateSnapshot?> GetLatestStateAsync(string appName, CancellationToken cancellationToken = default);
    Task ProcessSnapshotUpdateAsync(CancellationToken cancellationToken = default);
}
