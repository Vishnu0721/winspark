using WinSpark.Domain.Models.AI;
using WinSpark.Domain.Models.Communication;

namespace WinSpark.Domain.Interfaces.Agents;

public interface ICommunicationAgentManager
{
    IReadOnlyList<ICommunicationAgent> GetAgents();
    ICommunicationAgent? GetAgentForProcess(string processName);
    Task RegisterAgentAsync(ICommunicationAgent agent, CancellationToken cancellationToken = default);
    Task<ConversationContext?> ExtractContextForActiveAppAsync(CancellationToken cancellationToken = default);
    Task<ConversationContext?> ExtractContextForProcessAsync(string processName, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<ConversationContext>> ExtractAllContextsAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<MessageContext>> GetAllMessagesAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<CommunicationInsights>> GetAllInsightsAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<CommunicationRecommendation>> GetAllRecommendationsAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<DraftResponse>> GetAllDraftResponsesAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<DraftAutomationRule>> GetAllSuggestedAutomationsAsync(CancellationToken cancellationToken = default);
}
