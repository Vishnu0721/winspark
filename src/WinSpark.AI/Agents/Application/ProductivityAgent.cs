using WinSpark.Domain.Interfaces.Agents;
using WinSpark.Domain.Interfaces.AI;
using WinSpark.Domain.Interfaces.Engines;
using WinSpark.Domain.Interfaces.Repositories;
using WinSpark.Domain.Models.Agents;
using WinSpark.Domain.Models.AI;
using WinSpark.Domain.Models.Automation;

namespace WinSpark.AI.Agents.Application;

public sealed class ProductivityAgent : ApplicationAgentBase
{
    public const string Id = "productivity-agent";

    private readonly IEventRepository _eventRepository;
    private readonly IWindowDiscoveryEngine _discoveryEngine;
    private readonly IWorkflowDetectionEngine _workflowEngine;

    public ProductivityAgent(
        IEventRepository eventRepository,
        IWindowDiscoveryEngine discoveryEngine,
        IWorkflowDetectionEngine workflowEngine,
        IAISafetyService safetyService) : base(safetyService)
    {
        _eventRepository = eventRepository;
        _discoveryEngine = discoveryEngine;
        _workflowEngine = workflowEngine;
    }

    public override string AgentId => Id;
    public override string DisplayName => "Productivity Agent";
    public override string Description => "Analyzes application switching, repetitive actions, and workflow interruptions.";
    public override string Version => "1.0.0";

    public override AgentCapabilities Capabilities => new()
    {
        Flags = AgentCapabilityFlags.ContextExtraction | AgentCapabilityFlags.Recommendations |
                AgentCapabilityFlags.SuggestedAutomations | AgentCapabilityFlags.WorkflowDetection,
        Features = ["Application Switching", "Repetitive Actions", "Idle Detection", "Workflow Interruptions", "Productivity Score"]
    };

    public override IReadOnlyList<string> SupportedProcessNames { get; } = ["*"];

    public override bool SupportsProcess(string processName) => true;

    public override async Task<ApplicationAgentContext> ExtractContextAsync(CancellationToken cancellationToken = default)
    {
        var analysis = await AnalyzeProductivityAsync(cancellationToken).ConfigureAwait(false);
        return new ApplicationAgentContext
        {
            AgentId = AgentId,
            ProcessName = "system",
            Summary = $"Productivity score: {analysis.ProductivityScore:P0}. Switches: {analysis.ApplicationSwitchCount}, Repetitive: {analysis.RepetitiveActionCount}",
            Properties = new Dictionary<string, string>
            {
                ["productivityScore"] = analysis.ProductivityScore.ToString("F2"),
                ["switchCount"] = analysis.ApplicationSwitchCount.ToString(),
                ["repetitiveActions"] = analysis.RepetitiveActionCount.ToString(),
                ["interruptions"] = analysis.InterruptionCount.ToString()
            }
        };
    }

    public override async Task<IReadOnlyList<AgentRecommendation>> GetAgentRecommendationsAsync(CancellationToken cancellationToken = default)
    {
        var analysis = await AnalyzeProductivityAsync(cancellationToken).ConfigureAwait(false);
        return analysis.Recommendations;
    }

    public override async Task<IReadOnlyList<DraftAutomationRule>> GetSuggestedAutomationsAsync(CancellationToken cancellationToken = default)
    {
        var workflows = await _workflowEngine.GetRecentWorkflowsAsync(5, cancellationToken).ConfigureAwait(false);
        return workflows.Select(w => new DraftAutomationRule
        {
            Name = $"Automate workflow: {w.Name}",
            Description = $"Draft automation for detected workflow ({w.OccurrenceCount} occurrences). Approval required.",
            Trigger = new AutomationTriggerDefinition { TypeId = "trigger.window.opened", Parameters = new() { ["processName"] = w.Steps.FirstOrDefault() ?? "" } }
        }).ToList();
    }

    public override Task<IReadOnlyList<RuleTemplate>> GetRuleTemplatesAsync(CancellationToken cancellationToken = default)
    {
        return Task.FromResult<IReadOnlyList<RuleTemplate>>([
            new RuleTemplate
            {
                TemplateId = "productivity.focus-mode",
                AgentId = AgentId,
                Name = "Focus mode notification",
                Description = "Notify when frequent app switching is detected",
                Category = "Productivity",
                DraftRule = new DraftAutomationRule
                {
                    Name = "Focus mode notification",
                    Description = "Draft: alert on excessive context switching",
                    Trigger = new AutomationTriggerDefinition { TypeId = "trigger.window.activated" },
                    Actions = [new AutomationActionDefinition { TypeId = "action.show_notification", Parameters = new() { ["message"] = "Consider focusing on one task" } }]
                }
            }
        ]);
    }

    public async Task<ProductivityAnalysis> AnalyzeProductivityAsync(CancellationToken cancellationToken = default)
    {
        var events = await _eventRepository.GetRecentAsync(100, cancellationToken).ConfigureAwait(false);
        var activations = events.Where(e => e.EventType.ToString().Contains("Activated", StringComparison.OrdinalIgnoreCase)).ToList();
        var switchCount = activations.Count;

        var processGroups = activations.GroupBy(e => e.ProcessName).ToList();
        var repetitive = processGroups.Where(g => g.Count() >= 5).Sum(g => g.Count());

        var idleEvents = events.Where(e =>
            (DateTime.UtcNow - e.OccurredAtUtc).TotalMinutes > 5).ToList();
        var idleTime = TimeSpan.FromMinutes(idleEvents.Count);

        var interruptions = events.Count(e => e.EventType.ToString().Contains("Notification", StringComparison.OrdinalIgnoreCase));

        var score = Math.Clamp(1.0 - (switchCount * 0.01) - (repetitive * 0.005) + (processGroups.Count * 0.02), 0.1, 1.0);

        var recommendations = new List<AgentRecommendation>();
        if (switchCount > 20)
            recommendations.Add(CreateRecommendation(AgentId, "Productivity", "High application switching", $"Detected {switchCount} window activations. Consider batching similar tasks.", 0.8));
        if (repetitive >= 10)
            recommendations.Add(CreateRecommendation(AgentId, "Automation", "Repetitive actions detected", "User repeatedly performs same sequence. Automation opportunity identified.", 0.75));

        return new ProductivityAnalysis
        {
            ProductivityScore = score,
            ApplicationSwitchCount = switchCount,
            RepetitiveActionCount = repetitive,
            EstimatedIdleTime = idleTime,
            InterruptionCount = interruptions,
            Recommendations = recommendations
        };
    }
}
