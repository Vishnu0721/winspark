using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using WinSpark.Domain.Interfaces.EventBus;
using WinSpark.Domain.Interfaces.Plugins;
using WinSpark.Domain.Interfaces.Services;

namespace WinSpark.Infrastructure.Hosting;

public sealed class PluginHostedService : IHostedService, IDisposable
{
    private readonly IPluginManager _pluginManager;
    private readonly IPluginRegistry _pluginRegistry;
    private readonly IEventBus _eventBus;
    private readonly ILogger<PluginHostedService> _logger;
    private CancellationTokenSource? _cts;
    private Task? _pollTask;

    public PluginHostedService(
        IPluginManager pluginManager,
        IPluginRegistry pluginRegistry,
        IEventBus eventBus,
        ILogger<PluginHostedService> logger)
    {
        _pluginManager = pluginManager;
        _pluginRegistry = pluginRegistry;
        _eventBus = eventBus;
        _logger = logger;
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        await _pluginManager.DiscoverAndRegisterAsync(cancellationToken).ConfigureAwait(false);
        await _pluginManager.InitializeAllAsync(cancellationToken).ConfigureAwait(false);

        _cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _pollTask = PollEventProvidersAsync(_cts.Token);
        _logger.LogInformation("Plugin hosted service started");
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        if (_cts is not null)
        {
            await _cts.CancelAsync().ConfigureAwait(false);
            _cts.Dispose();
            _cts = null;
        }

        if (_pollTask is not null)
        {
            try { await _pollTask.ConfigureAwait(false); }
            catch (OperationCanceledException) { }
        }

        await _pluginManager.ShutdownAllAsync(cancellationToken).ConfigureAwait(false);
        _logger.LogInformation("Plugin hosted service stopped");
    }

    private async Task PollEventProvidersAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            foreach (var provider in _pluginRegistry.EventProviders)
            {
                try
                {
                    var events = await provider.PollEventsAsync(cancellationToken).ConfigureAwait(false);
                    foreach (var busEvent in events)
                        await _eventBus.PublishAsync(busEvent, cancellationToken).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Event provider poll failed: {Provider}", provider.Name);
                }
            }

            try
            {
                await Task.Delay(5000, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    public void Dispose() => _cts?.Dispose();
}
