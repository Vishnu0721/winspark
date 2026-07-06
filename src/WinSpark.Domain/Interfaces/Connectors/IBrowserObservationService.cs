using WinSpark.Domain.Models.Connectors;

namespace WinSpark.Domain.Interfaces.Connectors;

public interface IBrowserObservationService
{
    Task<BrowserObservationResult> ObserveWindowAsync(
        long windowHandle,
        string windowTitle,
        string processName,
        bool attemptUiaRead,
        CancellationToken cancellationToken = default);

    Task<BrowserObservationResult> MonitorWindowAsync(
        long windowHandle,
        string windowTitle,
        string processName,
        CancellationToken cancellationToken = default);
}
