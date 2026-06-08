using WinSpark.Domain.Entities;

namespace WinSpark.Domain.Interfaces.Engines;

public interface IEventMonitoringEngine
{
    event EventHandler<EventEntity>? EventDetected;

    IReadOnlyList<EventEntity> RecentEvents { get; }
    bool IsRunning { get; }

    Task StartAsync(CancellationToken cancellationToken = default);
    Task StopAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<EventEntity>> GetRecentEventsAsync(int count = 100, CancellationToken cancellationToken = default);
}
