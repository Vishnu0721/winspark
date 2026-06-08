using WinSpark.Domain.Models;

namespace WinSpark.Domain.Interfaces.Engines;

public interface IWindowDiscoveryEngine
{
    event EventHandler<WindowDiscoverySnapshot>? SnapshotUpdated;

    WindowDiscoverySnapshot? CurrentSnapshot { get; }
    bool IsRunning { get; }

    Task StartAsync(CancellationToken cancellationToken = default);
    Task StopAsync(CancellationToken cancellationToken = default);
    Task<WindowDiscoverySnapshot> DiscoverAsync(CancellationToken cancellationToken = default);
}
