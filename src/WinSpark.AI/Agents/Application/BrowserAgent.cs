using WinSpark.Domain.Constants;
using WinSpark.Domain.Interfaces.AI;
using WinSpark.Domain.Interfaces.Engines;
using WinSpark.Domain.Models.Agents;
using WinSpark.Domain.Models.AI;
using WinSpark.Domain.Models.Automation;
using WinSpark.Domain.Utilities;

namespace WinSpark.AI.Agents.Application;

public sealed class BrowserAgent : ApplicationAgentBase
{
    public const string Id = "browser-agent";

    private readonly IWindowDiscoveryEngine _discoveryEngine;

    public BrowserAgent(IWindowDiscoveryEngine discoveryEngine, IAISafetyService safetyService) : base(safetyService)
    {
        _discoveryEngine = discoveryEngine;
    }

    public override string AgentId => Id;
    public override string DisplayName => "Browser Agent";
    public override string Description => "Understands Chrome and Edge tabs, domains, and browsing workflows.";
    public override string Version => "1.0.0";

    public override AgentCapabilities Capabilities => new()
    {
        Flags = AgentCapabilityFlags.ApplicationDetection | AgentCapabilityFlags.ContextExtraction |
                AgentCapabilityFlags.Recommendations | AgentCapabilityFlags.SuggestedAutomations |
                AgentCapabilityFlags.RuleTemplates | AgentCapabilityFlags.WorkflowDetection,
        Features = ["Active Tab", "Domain Detection", "Browsing Context", "Security Alerts", "Privacy Warnings"]
    };

    public override IReadOnlyList<string> SupportedProcessNames { get; } = ["chrome", "msedge", "firefox"];

    public override Task<ApplicationAgentContext> ExtractContextAsync(CancellationToken cancellationToken = default)
    {
        var snapshot = _discoveryEngine.CurrentSnapshot;
        var browserWindow = snapshot?.Windows.FirstOrDefault(w => SupportsProcess(w.ProcessName) && w.IsActive)
            ?? snapshot?.Windows.FirstOrDefault(w => SupportsProcess(w.ProcessName));

        if (browserWindow is null)
        {
            return Task.FromResult(new ApplicationAgentContext
            {
                AgentId = AgentId,
                Summary = "No supported browser is currently open."
            });
        }

        var (page, domain, browserName) = BrowserTitleRules.ParseTitle(browserWindow.Title, browserWindow.ProcessName);
        var domainDisplay = string.IsNullOrEmpty(domain) ? "URL unavailable" : domain;
        var openWindows = snapshot?.Windows.Count(w => SupportsProcess(w.ProcessName)) ?? 0;

        return Task.FromResult(new ApplicationAgentContext
        {
            AgentId = AgentId,
            ProcessName = browserWindow.ProcessName,
            WindowTitle = browserWindow.Title,
            IsActive = browserWindow.IsActive,
            Properties = new Dictionary<string, string>
            {
                ["browser"] = browserName,
                ["domain"] = domainDisplay,
                ["page"] = page,
                ["tabTitle"] = page,
                ["url"] = domainDisplay,
                ["openBrowserWindows"] = openWindows.ToString()
            },
            Summary = BrowserTitleRules.BuildSummary(browserName, page, domainDisplay, "title")
        });
    }

    public override Task<IReadOnlyList<AgentRecommendation>> GetAgentRecommendationsAsync(CancellationToken cancellationToken = default)
    {
        var snapshot = _discoveryEngine.CurrentSnapshot;
        var browserWindow = snapshot?.Windows.FirstOrDefault(w => SupportsProcess(w.ProcessName));
        var recommendations = new List<AgentRecommendation>();

        if (browserWindow is not null)
        {
            var domain = BrowserTitleRules.ExtractDomainFromTitle(browserWindow.Title);
            if (BrowserTitleRules.IsSensitiveDomain(domain))
            {
                recommendations.Add(CreateRecommendation(AgentId, "Security",
                    "Sensitive site detected",
                    $"You are browsing a potentially sensitive domain ({domain}). Ensure winSpark AI privacy settings are configured.",
                    0.9));
            }

            recommendations.Add(CreateRecommendation(AgentId, "Productivity",
                $"Active browsing: {BrowserTitleRules.ExtractPageTitle(browserWindow.Title)}",
                "Consider bookmarking frequently visited pages or creating a workflow automation.",
                0.6));
        }

        return Task.FromResult<IReadOnlyList<AgentRecommendation>>(recommendations);
    }

    public override Task<IReadOnlyList<DraftAutomationRule>> GetSuggestedAutomationsAsync(CancellationToken cancellationToken = default)
    {
        return Task.FromResult<IReadOnlyList<DraftAutomationRule>>([
            new DraftAutomationRule
            {
                Name = "Notify when browser opens Gmail",
                Description = "Draft: Detect Gmail tab and show notification",
                Trigger = new AutomationTriggerDefinition { TypeId = AutomationTypeIds.TriggerWindowTitleChanged, Parameters = new() { ["processName"] = "chrome" } },
                Conditions = [new AutomationConditionDefinition { TypeId = AutomationTypeIds.ConditionWindowTitleContains, Parameters = new() { ["text"] = "Gmail" } }],
                Actions = [new AutomationActionDefinition { TypeId = AutomationTypeIds.ActionShowNotification, Parameters = new() { ["message"] = "Gmail tab active" } }]
            }
        ]);
    }

    public override Task<IReadOnlyList<RuleTemplate>> GetRuleTemplatesAsync(CancellationToken cancellationToken = default)
    {
        return Task.FromResult<IReadOnlyList<RuleTemplate>>([
            new RuleTemplate
            {
                TemplateId = "browser.chrome-opened",
                AgentId = AgentId,
                Name = "Notify when Chrome opens",
                Description = "Show notification when Google Chrome starts",
                Category = "Browser",
                DraftRule = new DraftAutomationRule
                {
                    Name = "Notify when Chrome opens",
                    Trigger = new AutomationTriggerDefinition { TypeId = AutomationTypeIds.TriggerProcessStarted, Parameters = new() { ["processName"] = "chrome" } },
                    Actions = [new AutomationActionDefinition { TypeId = AutomationTypeIds.ActionShowNotification, Parameters = new() { ["message"] = "Chrome started" } }]
                }
            },
            new RuleTemplate
            {
                TemplateId = "browser.edge-opened",
                AgentId = AgentId,
                Name = "Notify when Edge opens",
                Description = "Show notification when Microsoft Edge starts",
                Category = "Browser",
                DraftRule = new DraftAutomationRule
                {
                    Name = "Notify when Edge opens",
                    Trigger = new AutomationTriggerDefinition { TypeId = AutomationTypeIds.TriggerProcessStarted, Parameters = new() { ["processName"] = "msedge" } },
                    Actions = [new AutomationActionDefinition { TypeId = AutomationTypeIds.ActionShowNotification, Parameters = new() { ["message"] = "Edge started" } }]
                }
            }
        ]);
    }
}
