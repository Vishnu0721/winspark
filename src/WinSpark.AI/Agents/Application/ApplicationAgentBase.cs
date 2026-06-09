using System.Diagnostics;
using WinSpark.Domain.Interfaces.Agents;
using WinSpark.Domain.Interfaces.AI;
using WinSpark.Domain.Models.Agents;
using WinSpark.Domain.Models.AI;

namespace WinSpark.AI.Agents.Application;

public abstract class ApplicationAgentBase : IApplicationAgent
{
    protected readonly IAISafetyService SafetyService;

    protected ApplicationAgentBase(IAISafetyService safetyService) => SafetyService = safetyService;

    public abstract string AgentId { get; }
    public abstract string DisplayName { get; }
    public abstract string Description { get; }
    public abstract string Version { get; }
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

    public virtual Task<string?> ProcessAsync(string input, CancellationToken cancellationToken = default)
    {
        return ExtractContextAsync(cancellationToken).ContinueWith(t => (string?)t.Result.Summary, cancellationToken);
    }

    public abstract Task<ApplicationAgentContext> ExtractContextAsync(CancellationToken cancellationToken = default);
    public abstract Task<IReadOnlyList<AgentRecommendation>> GetAgentRecommendationsAsync(CancellationToken cancellationToken = default);
    public abstract Task<IReadOnlyList<DraftAutomationRule>> GetSuggestedAutomationsAsync(CancellationToken cancellationToken = default);
    public abstract Task<IReadOnlyList<RuleTemplate>> GetRuleTemplatesAsync(CancellationToken cancellationToken = default);

    public virtual async Task<ApplicationAgentHealthStatus> GetAgentHealthAsync(CancellationToken cancellationToken = default)
    {
        var sw = Stopwatch.StartNew();
        try
        {
            var context = await ExtractContextAsync(cancellationToken).ConfigureAwait(false);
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

    protected static AgentRecommendation CreateRecommendation(string agentId, string category, string title, string description, double confidence) =>
        new()
        {
            AgentId = agentId,
            Category = category,
            Title = title,
            Description = description,
            Confidence = confidence,
            RequiresUserApproval = true
        };

    protected async Task LogAuditAsync(string action, string details, CancellationToken cancellationToken) =>
        await SafetyService.LogAuditAsync($"agent.{AgentId}.{action}", details, cancellationToken).ConfigureAwait(false);
}
