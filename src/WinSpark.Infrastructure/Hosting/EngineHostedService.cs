using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using WinSpark.Domain.Interfaces.Engines;

namespace WinSpark.Infrastructure.Hosting;

public sealed class EngineHostedService : IHostedService, IDisposable
{
    private readonly IWindowDiscoveryEngine _discoveryEngine;
    private readonly IEventMonitoringEngine _eventEngine;
    private readonly IApplicationStateEngine _stateEngine;
    private readonly ILogger<EngineHostedService> _logger;
    private Timer? _stateTimer;

    public EngineHostedService(
        IWindowDiscoveryEngine discoveryEngine,
        IEventMonitoringEngine eventEngine,
        IApplicationStateEngine stateEngine,
        ILogger<EngineHostedService> logger)
    {
        _discoveryEngine = discoveryEngine;
        _eventEngine = eventEngine;
        _stateEngine = stateEngine;
        _logger = logger;
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        _logger.LogInformation("Starting winSpark background engines");
        await _eventEngine.StartAsync(cancellationToken).ConfigureAwait(false);
        await _discoveryEngine.StartAsync(cancellationToken).ConfigureAwait(false);
        _discoveryEngine.SnapshotUpdated += OnSnapshotUpdated;
        _stateTimer = new Timer(async _ => await OnStateTimerAsync().ConfigureAwait(false), null, TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(10));
        _logger.LogInformation("winSpark background engines are running");
    }

    private void OnSnapshotUpdated(object? sender, Domain.Models.WindowDiscoverySnapshot snapshot)
        => _ = _stateEngine.ProcessSnapshotUpdateAsync();

    private async Task OnStateTimerAsync()
    {
        try { await _stateEngine.ProcessSnapshotUpdateAsync().ConfigureAwait(false); }
        catch (Exception ex) { _logger.LogDebug(ex, "Application state capture tick failed"); }
    }

    public void Dispose() => _stateTimer?.Dispose();

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        _logger.LogInformation("Stopping winSpark background engines");
        _discoveryEngine.SnapshotUpdated -= OnSnapshotUpdated;
        _stateTimer?.Change(Timeout.Infinite, Timeout.Infinite);
        await _discoveryEngine.StopAsync(cancellationToken).ConfigureAwait(false);
        await _eventEngine.StopAsync(cancellationToken).ConfigureAwait(false);
        _logger.LogInformation("winSpark background engines stopped");
    }
}
