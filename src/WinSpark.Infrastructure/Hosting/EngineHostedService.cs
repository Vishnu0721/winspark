using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using WinSpark.Domain.Interfaces.Engines;

namespace WinSpark.Infrastructure.Hosting;

public sealed class EngineHostedService : IHostedService
{
    private readonly IWindowDiscoveryEngine _discoveryEngine;
    private readonly IEventMonitoringEngine _eventEngine;
    private readonly ILogger<EngineHostedService> _logger;

    public EngineHostedService(
        IWindowDiscoveryEngine discoveryEngine,
        IEventMonitoringEngine eventEngine,
        ILogger<EngineHostedService> logger)
    {
        _discoveryEngine = discoveryEngine;
        _eventEngine = eventEngine;
        _logger = logger;
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        _logger.LogInformation("Starting winSpark background engines");
        await _eventEngine.StartAsync(cancellationToken).ConfigureAwait(false);
        await _discoveryEngine.StartAsync(cancellationToken).ConfigureAwait(false);
        _logger.LogInformation("winSpark background engines are running");
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        _logger.LogInformation("Stopping winSpark background engines");
        await _discoveryEngine.StopAsync(cancellationToken).ConfigureAwait(false);
        await _eventEngine.StopAsync(cancellationToken).ConfigureAwait(false);
        _logger.LogInformation("winSpark background engines stopped");
    }
}
