using WinSpark.Domain.Constants;
using WinSpark.Domain.Interfaces.Agents;
using WinSpark.Domain.Models.Agents;
using WinSpark.Domain.Models.AI;
using WinSpark.Domain.Models.Automation;

namespace WinSpark.AI.Agents.Application;

public sealed class RuleTemplateLibrary : IRuleTemplateLibrary
{
    private readonly IApplicationAgentManager _agentManager;

    public RuleTemplateLibrary(IApplicationAgentManager agentManager) => _agentManager = agentManager;

    public IReadOnlyList<RuleTemplate> GetBuiltInTemplates() =>
    [
        new RuleTemplate
        {
            TemplateId = "builtin.explorer-focus",
            AgentId = ExplorerAgent.Id,
            Name = "Focus Explorer on open",
            Description = "Bring File Explorer to front when opened",
            Category = "Explorer",
            DraftRule = new DraftAutomationRule
            {
                Name = "Focus Explorer on open",
                Trigger = new AutomationTriggerDefinition { TypeId = AutomationTypeIds.TriggerWindowOpened, Parameters = new() { ["processName"] = "explorer" } },
                Actions = [new AutomationActionDefinition { TypeId = AutomationTypeIds.ActionBringToFront, Parameters = new() { ["processName"] = "explorer" } }]
            }
        },
        new RuleTemplate
        {
            TemplateId = "builtin.notepad-log",
            AgentId = NotepadAgent.Id,
            Name = "Log Notepad session",
            Description = "Log event when Notepad is activated",
            Category = "Notepad",
            DraftRule = new DraftAutomationRule
            {
                Name = "Log Notepad session",
                Trigger = new AutomationTriggerDefinition { TypeId = AutomationTypeIds.TriggerWindowActivated, Parameters = new() { ["processName"] = "notepad" } },
                Actions = [new AutomationActionDefinition { TypeId = AutomationTypeIds.ActionLogEvent, Parameters = new() { ["message"] = "Notepad activated" } }]
            }
        },
        new RuleTemplate
        {
            TemplateId = "builtin.browser-notify",
            AgentId = BrowserAgent.Id,
            Name = "Browser opened notification",
            Description = "Notify when a browser process starts",
            Category = "Browser",
            DraftRule = new DraftAutomationRule
            {
                Name = "Browser opened notification",
                Trigger = new AutomationTriggerDefinition { TypeId = AutomationTypeIds.TriggerProcessStarted, Parameters = new() { ["processName"] = "chrome" } },
                Actions = [new AutomationActionDefinition { TypeId = AutomationTypeIds.ActionShowNotification, Parameters = new() { ["message"] = "Browser started" } }]
            }
        },
        new RuleTemplate
        {
            TemplateId = "builtin.productivity-focus",
            AgentId = ProductivityAgent.Id,
            Name = "Focus mode alert",
            Description = "Alert on excessive context switching",
            Category = "Productivity",
            DraftRule = new DraftAutomationRule
            {
                Name = "Focus mode alert",
                Trigger = new AutomationTriggerDefinition { TypeId = AutomationTypeIds.TriggerWindowActivated },
                Actions = [new AutomationActionDefinition { TypeId = AutomationTypeIds.ActionShowNotification, Parameters = new() { ["message"] = "Consider focusing on one task" } }]
            }
        }
    ];

    public async Task<IReadOnlyList<RuleTemplate>> GetAllTemplatesAsync(CancellationToken cancellationToken = default)
    {
        var builtIn = GetBuiltInTemplates().ToList();
        var agentTemplates = await _agentManager.GetAllRuleTemplatesAsync(cancellationToken).ConfigureAwait(false);
        builtIn.AddRange(agentTemplates);
        return builtIn.DistinctBy(t => t.TemplateId).ToList();
    }

    public async Task<RuleTemplate?> GetTemplateAsync(string templateId, CancellationToken cancellationToken = default)
    {
        var all = await GetAllTemplatesAsync(cancellationToken).ConfigureAwait(false);
        return all.FirstOrDefault(t => t.TemplateId == templateId);
    }
}
