using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using WinSpark.Domain.Entities;
using WinSpark.Domain.Interfaces.Agents;
using WinSpark.Domain.Interfaces.AI;
using WinSpark.Domain.Interfaces.EventBus;
using WinSpark.Domain.Models;
using WinSpark.AI.Agents.Application;

namespace WinSpark.AI.Hosting;

public sealed class ApplicationAgentHostedService : IHostedService
{
    private readonly IWorkflowDetectionEngine _workflowEngine;
    private readonly IApplicationAgentManager _agentManager;
    private readonly IAgentHealthMonitoring _healthMonitoring;
    private readonly AgentMarketplaceFoundation _marketplace;
    private readonly IAISafetyService _safetyService;
    private readonly IEventBus _eventBus;
    private readonly ILogger<ApplicationAgentHostedService> _logger;

    public ApplicationAgentHostedService(
        IWorkflowDetectionEngine workflowEngine,
        IApplicationAgentManager agentManager,
        IAgentHealthMonitoring healthMonitoring,
        AgentMarketplaceFoundation marketplace,
        IAISafetyService safetyService,
        IEventBus eventBus,
        ILogger<ApplicationAgentHostedService> logger)
    {
        _workflowEngine = workflowEngine;
        _agentManager = agentManager;
        _healthMonitoring = healthMonitoring;
        _marketplace = marketplace;
        _safetyService = safetyService;
        _eventBus = eventBus;
        _logger = logger;
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        await _marketplace.InitializeBuiltInPackagesAsync(cancellationToken).ConfigureAwait(false);

        _eventBus.Subscribe("window.activated", OnWindowEventAsync);
        _eventBus.Subscribe("window.opened", OnWindowEventAsync);
        _eventBus.Subscribe("process.started", OnWindowEventAsync);

        await _healthMonitoring.CheckAllAgentsAsync(cancellationToken).ConfigureAwait(false);
        await _safetyService.LogAuditAsync("agents.started", $"Registered {_agentManager.GetAgents().Count} application agents", cancellationToken).ConfigureAwait(false);

        _logger.LogInformation("Application Agent Hosted Service started with {Count} agents", _agentManager.GetAgents().Count);
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        _logger.LogInformation("Application Agent Hosted Service stopped");
        return Task.CompletedTask;
    }

    private async Task OnWindowEventAsync(BusEvent busEvent, CancellationToken cancellationToken)
    {
        if (busEvent.Payload is not EventEntity evt)
            return;

        try
        {
            await _workflowEngine.RecordStepAsync(evt.ProcessName, evt.WindowTitle, cancellationToken).ConfigureAwait(false);

            var agent = _agentManager.GetAgentForProcess(evt.ProcessName);
            if (agent is not null)
                await agent.ExtractContextAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Application agent event handler failed for {Process}", evt.ProcessName);
        }
    }
}
