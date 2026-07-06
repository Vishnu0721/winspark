using WinSpark.Domain.Models.Connectors;

namespace WinSpark.Domain.Interfaces.Connectors;

public interface IAppWindowObservationService
{
    Task<AppWindowObservationResult> ObserveWindowAsync(
        long windowHandle,
        string windowTitle,
        string processName,
        CancellationToken cancellationToken = default);

    Task<AppWindowObservationResult> MonitorWindowAsync(
        long windowHandle,
        string windowTitle,
        string processName,
        CancellationToken cancellationToken = default);
}
