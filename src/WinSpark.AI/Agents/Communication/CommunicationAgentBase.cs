using System.Diagnostics;
using WinSpark.Domain.Interfaces.Agents;
using WinSpark.Domain.Interfaces.AI;
using WinSpark.Domain.Models.Agents;
using WinSpark.Domain.Models.AI;
using WinSpark.Domain.Models.Communication;

namespace WinSpark.AI.Agents.Communication;

public abstract class CommunicationAgentBase : ICommunicationAgent
{
    protected readonly IAISafetyService SafetyService;

    protected CommunicationAgentBase(IAISafetyService safetyService) => SafetyService = safetyService;

    public abstract string AgentId { get; }
    public abstract string DisplayName { get; }
    public abstract string Description { get; }
    public abstract string Version { get; }
    public abstract string Platform { get; }
    public abstract AgentCapabilities Capabilities { get; }
    public abstract IReadOnlyList<string> SupportedProcessNames { get; }
    public virtual bool IsEnabled => true;

    public virtual bool SupportsProcess(string processName)
    {
        if (string.IsNullOrWhiteSpace(processName))
            return false;

        var normalized = processName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            ? processName[..^4]
            : processName;

        return SupportedProcessNames.Any(p =>
            string.Equals(p, normalized, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(p, processName, StringComparison.OrdinalIgnoreCase));
    }

    public virtual Task<string?> ProcessAsync(string input, CancellationToken cancellationToken = default) =>
        ExtractConversationContextAsync(cancellationToken).ContinueWith(t => (string?)t.Result.Summary, cancellationToken);

    public abstract Task<ConversationContext> ExtractConversationContextAsync(CancellationToken cancellationToken = default);
    public abstract Task<IReadOnlyList<MessageContext>> ExtractMessagesAsync(CancellationToken cancellationToken = default);
    public abstract Task<CommunicationInsights> GetInsightsAsync(CancellationToken cancellationToken = default);
    public abstract Task<IReadOnlyList<CommunicationRecommendation>> GetCommunicationRecommendationsAsync(CancellationToken cancellationToken = default);
    public abstract Task<IReadOnlyList<DraftResponse>> GetDraftResponsesAsync(CancellationToken cancellationToken = default);
    public abstract Task<IReadOnlyList<DraftAutomationRule>> GetSuggestedAutomationsAsync(CancellationToken cancellationToken = default);

    public virtual async Task<ApplicationAgentHealthStatus> GetAgentHealthAsync(CancellationToken cancellationToken = default)
    {
        var sw = Stopwatch.StartNew();
        try
        {
            var context = await ExtractConversationContextAsync(cancellationToken).ConfigureAwait(false);
            return new ApplicationAgentHealthStatus
            {
                AgentId = AgentId,
                IsHealthy = true,
                IsInstalled = true,
                Message = context.IsActive ? "Active" : "Idle",
                Latency = sw.Elapsed
            };
        }
        catch (Exception ex)
        {
            return new ApplicationAgentHealthStatus
            {
                AgentId = AgentId,
                IsHealthy = false,
                Message = ex.Message,
                Latency = sw.Elapsed
            };
        }
    }

    protected static CommunicationRecommendation CreateRecommendation(string agentId, string category, string title, string description, double confidence) =>
        new()
        {
            AgentId = agentId,
            Category = category,
            Title = title,
            Description = description,
            Confidence = confidence,
            RequiresUserApproval = true
        };

    protected static DraftResponse CreateDraftResponse(string agentId, string conversationTitle, string subject, string body, string tone = "Professional") =>
        new()
        {
            AgentId = agentId,
            ConversationTitle = conversationTitle,
            Subject = subject,
            Body = body,
            Tone = tone,
            RequiresUserApproval = true
        };

    protected async Task LogAuditAsync(string action, string details, CancellationToken cancellationToken) =>
        await SafetyService.LogAuditAsync($"communication.{AgentId}.{action}", details, cancellationToken).ConfigureAwait(false);
}
