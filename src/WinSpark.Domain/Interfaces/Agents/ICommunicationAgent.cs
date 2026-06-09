using WinSpark.Domain.Interfaces.AI;
using WinSpark.Domain.Models.Agents;
using WinSpark.Domain.Models.AI;
using WinSpark.Domain.Models.Communication;

namespace WinSpark.Domain.Interfaces.Agents;

public interface ICommunicationAgent : IAgent
{
    string Version { get; }
    AgentCapabilities Capabilities { get; }
    IReadOnlyList<string> SupportedProcessNames { get; }
    bool SupportsProcess(string processName);
    Task<ConversationContext> ExtractConversationContextAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<MessageContext>> ExtractMessagesAsync(CancellationToken cancellationToken = default);
    Task<CommunicationInsights> GetInsightsAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<CommunicationRecommendation>> GetCommunicationRecommendationsAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<DraftResponse>> GetDraftResponsesAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<DraftAutomationRule>> GetSuggestedAutomationsAsync(CancellationToken cancellationToken = default);
    Task<ApplicationAgentHealthStatus> GetAgentHealthAsync(CancellationToken cancellationToken = default);
}
