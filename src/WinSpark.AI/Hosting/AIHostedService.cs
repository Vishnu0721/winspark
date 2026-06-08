using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using WinSpark.Domain.Interfaces.AI;
using WinSpark.Domain.Interfaces.EventBus;
using WinSpark.Domain.Models;

namespace WinSpark.AI.Hosting;

public sealed class AIHostedService : IHostedService
{
    private readonly IAIGateway _gateway;
    private readonly IAISafetyService _safetyService;
    private readonly IEventBus _eventBus;
    private readonly IEventAnalysisEngine _eventAnalysisEngine;
    private readonly IDesktopContextEngine _contextEngine;
    private readonly ILogger<AIHostedService> _logger;

    public AIHostedService(
        IAIGateway gateway,
        IAISafetyService safetyService,
        IEventBus eventBus,
        IEventAnalysisEngine eventAnalysisEngine,
        IDesktopContextEngine contextEngine,
        ILogger<AIHostedService> logger)
    {
        _gateway = gateway;
        _safetyService = safetyService;
        _eventBus = eventBus;
        _eventAnalysisEngine = eventAnalysisEngine;
        _contextEngine = contextEngine;
        _logger = logger;
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        if (_gateway is Gateway.AIGateway concreteGateway)
            await concreteGateway.InitializeAsync(cancellationToken).ConfigureAwait(false);

        if (_safetyService is Security.AISafetyLayer safetyLayer)
            await safetyLayer.InitializeAsync(cancellationToken).ConfigureAwait(false);

        _eventBus.Subscribe("ai.*", OnBusEventAsync);
        _eventBus.Subscribe("window.*", OnBusEventAsync);
        _eventBus.Subscribe("process.*", OnBusEventAsync);
        _eventBus.Subscribe("notification.*", OnBusEventAsync);

        _logger.LogInformation("AI Hosted Service started. AI enabled: {Enabled}", _gateway.IsEnabled);
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        _logger.LogInformation("AI Hosted Service stopped");
        return Task.CompletedTask;
    }

    private async Task OnBusEventAsync(BusEvent busEvent, CancellationToken cancellationToken)
    {
        if (!_gateway.IsEnabled)
            return;

        try
        {
            if (busEvent.Payload is Domain.Entities.EventEntity eventEntity)
                await _eventAnalysisEngine.AnalyzeEventAsync(eventEntity, cancellationToken).ConfigureAwait(false);

            if (busEvent.EventType is "window.activated" or "window.opened")
            {
                var context = await _contextEngine.BuildCurrentContextAsync(cancellationToken).ConfigureAwait(false);
                await _contextEngine.SaveSnapshotAsync(context, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "AI event handler failed for {EventType}", busEvent.EventType);
        }
    }
}
