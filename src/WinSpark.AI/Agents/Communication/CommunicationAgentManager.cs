using System.Text.Json;
using WinSpark.Domain.Interfaces.Agents;
using WinSpark.Domain.Interfaces.Engines;
using WinSpark.Domain.Interfaces.Repositories;
using WinSpark.Domain.Models.AI;
using WinSpark.Domain.Models.Communication;

namespace WinSpark.AI.Agents.Communication;

public sealed class CommunicationAgentManager : ICommunicationAgentManager
{
    private readonly List<ICommunicationAgent> _agents = [];
    private readonly IWindowDiscoveryEngine _discoveryEngine;
    private readonly ICommunicationContextRepository _contextRepository;
    private readonly ICommunicationRecommendationRepository _recommendationRepository;

    public CommunicationAgentManager(
        IEnumerable<ICommunicationAgent> agents,
        IWindowDiscoveryEngine discoveryEngine,
        ICommunicationContextRepository contextRepository,
        ICommunicationRecommendationRepository recommendationRepository)
    {
        _agents.AddRange(agents);
        _discoveryEngine = discoveryEngine;
        _contextRepository = contextRepository;
        _recommendationRepository = recommendationRepository;
    }

    public IReadOnlyList<ICommunicationAgent> GetAgents() => _agents;

    public ICommunicationAgent? GetAgentForProcess(string processName) =>
        _agents.FirstOrDefault(a => a.IsEnabled && a.SupportsProcess(processName));

    public async Task RegisterAgentAsync(ICommunicationAgent agent, CancellationToken cancellationToken = default)
    {
        if (_agents.All(a => a.AgentId != agent.AgentId))
            _agents.Add(agent);
        await Task.CompletedTask.ConfigureAwait(false);
    }

    public async Task<ConversationContext?> ExtractContextForActiveAppAsync(CancellationToken cancellationToken = default)
    {
        var active = _discoveryEngine.CurrentSnapshot?.Windows.FirstOrDefault(w => w.IsActive);
        if (active is null)
            return null;

        return await ExtractContextForProcessAsync(active.ProcessName, cancellationToken).ConfigureAwait(false);
    }

    public async Task<ConversationContext?> ExtractContextForProcessAsync(string processName, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(processName))
            return null;

        await _discoveryEngine.DiscoverAsync(cancellationToken).ConfigureAwait(false);

        var agent = GetAgentForProcess(processName);
        if (agent is null)
            return null;

        var context = await agent.ExtractConversationContextAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await PersistContextAsync(context, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            // Context extraction succeeded even if persistence failed.
        }
        return context;
    }

    public async Task<IReadOnlyList<MessageContext>> GetAllMessagesAsync(CancellationToken cancellationToken = default)
    {
        var all = new List<MessageContext>();
        foreach (var agent in _agents.Where(a => a.IsEnabled))
            all.AddRange(await agent.ExtractMessagesAsync(cancellationToken).ConfigureAwait(false));
        return all;
    }

    public async Task<IReadOnlyList<CommunicationInsights>> GetAllInsightsAsync(CancellationToken cancellationToken = default)
    {
        var all = new List<CommunicationInsights>();
        foreach (var agent in _agents.Where(a => a.IsEnabled))
            all.Add(await agent.GetInsightsAsync(cancellationToken).ConfigureAwait(false));
        return all;
    }

    public async Task<IReadOnlyList<CommunicationRecommendation>> GetAllRecommendationsAsync(CancellationToken cancellationToken = default)
    {
        var all = new List<CommunicationRecommendation>();
        foreach (var agent in _agents.Where(a => a.IsEnabled))
        {
            var recs = await agent.GetCommunicationRecommendationsAsync(cancellationToken).ConfigureAwait(false);
            all.AddRange(recs);

            foreach (var rec in recs)
            {
                try
                {
                    await _recommendationRepository.InsertAsync(new Domain.Entities.CommunicationRecommendationEntity
                    {
                        RecommendationId = rec.RecommendationId,
                        AgentId = rec.AgentId,
                        Category = rec.Category,
                        Title = rec.Title,
                        Description = rec.Description,
                        Confidence = rec.Confidence,
                        GeneratedAtUtc = rec.GeneratedAtUtc
                    }, cancellationToken).ConfigureAwait(false);
                }
                catch
                {
                    // Ignore duplicate or transient persistence errors during refresh.
                }
            }
        }

        return all;
    }

    public async Task<IReadOnlyList<DraftResponse>> GetAllDraftResponsesAsync(CancellationToken cancellationToken = default)
    {
        var all = new List<DraftResponse>();
        foreach (var agent in _agents.Where(a => a.IsEnabled))
            all.AddRange(await agent.GetDraftResponsesAsync(cancellationToken).ConfigureAwait(false));
        return all;
    }

    public async Task<IReadOnlyList<DraftAutomationRule>> GetAllSuggestedAutomationsAsync(CancellationToken cancellationToken = default)
    {
        var all = new List<DraftAutomationRule>();
        foreach (var agent in _agents.Where(a => a.IsEnabled))
            all.AddRange(await agent.GetSuggestedAutomationsAsync(cancellationToken).ConfigureAwait(false));
        return all;
    }

    public async Task<IReadOnlyList<ConversationContext>> ExtractAllContextsAsync(CancellationToken cancellationToken = default)
    {
        var all = new List<ConversationContext>();
        foreach (var agent in _agents.Where(a => a.IsEnabled))
        {
            var context = await agent.ExtractConversationContextAsync(cancellationToken).ConfigureAwait(false);
            all.Add(context);
            await PersistContextAsync(context, cancellationToken).ConfigureAwait(false);
        }

        return all;
    }

    private async Task PersistContextAsync(ConversationContext context, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(context.AgentId))
            return;

        await _contextRepository.InsertAsync(new Domain.Entities.CommunicationContextEntity
        {
            ContextId = context.ContextId,
            AgentId = context.AgentId,
            Platform = context.Platform,
            ProcessName = context.ProcessName,
            WindowTitle = context.WindowTitle,
            ConversationTitle = context.ConversationTitle,
            ConversationType = context.ConversationType,
            Summary = context.Summary,
            PropertiesJson = JsonSerializer.Serialize(context.Properties),
            UnreadCount = context.UnreadCount,
            IsActive = context.IsActive,
            CapturedAtUtc = context.CapturedAtUtc
        }, cancellationToken).ConfigureAwait(false);
    }
}
