using WinSpark.Domain.Interfaces.AI;

namespace WinSpark.AI.Agents;

public sealed class ContextAgent : IAgent
{
    private readonly IDesktopContextEngine _contextEngine;

    public ContextAgent(IDesktopContextEngine contextEngine) => _contextEngine = contextEngine;

    public string AgentId => "context-agent";
    public string DisplayName => "Context Agent";
    public string Description => "Summarizes current desktop context.";
    public bool IsEnabled => true;

    public async Task<string?> ProcessAsync(string input, CancellationToken cancellationToken = default)
    {
        var context = await _contextEngine.BuildCurrentContextAsync(cancellationToken).ConfigureAwait(false);
        return context.Summary;
    }
}

public sealed class RecommendationAgent : IAgent
{
    private readonly IRecommendationEngine _recommendationEngine;

    public RecommendationAgent(IRecommendationEngine recommendationEngine) => _recommendationEngine = recommendationEngine;

    public string AgentId => "recommendation-agent";
    public string DisplayName => "Recommendation Agent";
    public string Description => "Generates productivity and automation recommendations.";
    public bool IsEnabled => true;

    public async Task<string?> ProcessAsync(string input, CancellationToken cancellationToken = default)
    {
        var items = await _recommendationEngine.GetRecommendationsAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        return string.Join("\n", items.Select(r => $"- [{r.Category}] {r.Title}: {r.Description}"));
    }
}

public sealed class IntentAgent : IAgent
{
    private readonly IIntentProcessor _intentProcessor;

    public IntentAgent(IIntentProcessor intentProcessor) => _intentProcessor = intentProcessor;

    public string AgentId => "intent-agent";
    public string DisplayName => "Intent Agent";
    public string Description => "Converts natural language into draft automation rules.";
    public bool IsEnabled => true;

    public async Task<string?> ProcessAsync(string input, CancellationToken cancellationToken = default)
    {
        var result = await _intentProcessor.ProcessIntentAsync(input, cancellationToken).ConfigureAwait(false);
        return result.Success ? result.InterpretedIntent : result.ErrorMessage;
    }
}
