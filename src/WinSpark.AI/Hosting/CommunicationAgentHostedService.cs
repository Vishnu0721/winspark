using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using WinSpark.Domain.Entities;
using WinSpark.Domain.Interfaces.Agents;
using WinSpark.Domain.Interfaces.AI;
using WinSpark.Domain.Interfaces.EventBus;
using WinSpark.Domain.Models;

namespace WinSpark.AI.Hosting;

public sealed class CommunicationAgentHostedService : IHostedService
{
    private readonly ICommunicationAgentManager _agentManager;
    private readonly IConversationAnalysisEngine _conversationEngine;
    private readonly IMeetingAnalysisEngine _meetingEngine;
    private readonly IActionItemEngine _actionItemEngine;
    private readonly IAISafetyService _safetyService;
    private readonly IEventBus _eventBus;
    private readonly ILogger<CommunicationAgentHostedService> _logger;

    public CommunicationAgentHostedService(
        ICommunicationAgentManager agentManager,
        IConversationAnalysisEngine conversationEngine,
        IMeetingAnalysisEngine meetingEngine,
        IActionItemEngine actionItemEngine,
        IAISafetyService safetyService,
        IEventBus eventBus,
        ILogger<CommunicationAgentHostedService> logger)
    {
        _agentManager = agentManager;
        _conversationEngine = conversationEngine;
        _meetingEngine = meetingEngine;
        _actionItemEngine = actionItemEngine;
        _safetyService = safetyService;
        _eventBus = eventBus;
        _logger = logger;
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        _eventBus.Subscribe("window.activated", OnCommunicationEventAsync);
        _eventBus.Subscribe("window.title_changed", OnCommunicationEventAsync);
        _eventBus.Subscribe("notification.received", OnCommunicationEventAsync);

        await _safetyService.LogAuditAsync("communication.agents.started",
            $"Registered {_agentManager.GetAgents().Count} communication agents (no autonomous sending)",
            cancellationToken).ConfigureAwait(false);

        _logger.LogInformation("Communication Agent Hosted Service started with {Count} agents", _agentManager.GetAgents().Count);
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        _logger.LogInformation("Communication Agent Hosted Service stopped");
        return Task.CompletedTask;
    }

    private async Task OnCommunicationEventAsync(BusEvent busEvent, CancellationToken cancellationToken)
    {
        if (busEvent.Payload is not EventEntity evt)
            return;

        try
        {
            var agent = _agentManager.GetAgentForProcess(evt.ProcessName);
            if (agent is null)
                return;

            var context = await agent.ExtractConversationContextAsync(cancellationToken).ConfigureAwait(false);
            var messages = await agent.ExtractMessagesAsync(cancellationToken).ConfigureAwait(false);

            await _conversationEngine.AnalyzeConversationAsync(context, messages, cancellationToken).ConfigureAwait(false);
            await _meetingEngine.AnalyzeMeetingsAsync([context], messages, cancellationToken).ConfigureAwait(false);
            await _actionItemEngine.ExtractActionItemsAsync([context], messages, cancellationToken).ConfigureAwait(false);

            await _safetyService.LogAuditAsync($"communication.{agent.AgentId}.context_observed",
                $"Observed context: {context.Summary} (read-only, no messages sent)",
                cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Communication agent event handler failed for {Process}", evt.ProcessName);
        }
    }
}
