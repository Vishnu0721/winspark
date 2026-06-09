using System.Text.Json;
using WinSpark.Domain.Constants;
using WinSpark.Domain.Enums;
using WinSpark.Domain.Interfaces.AI;
using WinSpark.Domain.Interfaces.Engines;
using WinSpark.Domain.Models.Agents;
using WinSpark.Domain.Models.AI;
using WinSpark.Domain.Models.Automation;

namespace WinSpark.AI.Agents.Application;

public sealed class NotepadAgent : ApplicationAgentBase
{
    public const string Id = "notepad-agent";

    private readonly IWindowDiscoveryEngine _discoveryEngine;
    private readonly IAIMemoryService _memoryService;

    public NotepadAgent(
        IWindowDiscoveryEngine discoveryEngine,
        IAIMemoryService memoryService,
        IAISafetyService safetyService) : base(safetyService)
    {
        _discoveryEngine = discoveryEngine;
        _memoryService = memoryService;
    }

    public override string AgentId => Id;
    public override string DisplayName => "Notepad Agent";
    public override string Description => "Tracks Notepad documents, usage patterns, and text editing workflows.";
    public override string Version => "1.0.0";

    public override AgentCapabilities Capabilities => new()
    {
        Flags = AgentCapabilityFlags.ApplicationDetection | AgentCapabilityFlags.ContextExtraction |
                AgentCapabilityFlags.Recommendations | AgentCapabilityFlags.SuggestedAutomations |
                AgentCapabilityFlags.RuleTemplates,
        Features = ["Document Detection", "Open Documents", "Recent Documents", "Usage Patterns"]
    };

    public override IReadOnlyList<string> SupportedProcessNames { get; } = ["notepad", "Notepad"];

    public override async Task<ApplicationAgentContext> ExtractContextAsync(CancellationToken cancellationToken = default)
    {
        var snapshot = _discoveryEngine.CurrentSnapshot;
        var notepadWindows = snapshot?.Windows.Where(w => SupportsProcess(w.ProcessName)).ToList() ?? [];

        if (notepadWindows.Count == 0)
        {
            return new ApplicationAgentContext
            {
                AgentId = AgentId,
                ProcessName = "notepad",
                Summary = "Notepad is not currently open."
            };
        }

        var documents = notepadWindows.Select(w => ExtractDocumentName(w.Title)).Where(d => !string.IsNullOrEmpty(d)).ToList();
        foreach (var doc in documents)
            await TrackDocumentAsync(doc, cancellationToken).ConfigureAwait(false);

        var recent = await GetRecentDocumentsAsync(cancellationToken).ConfigureAwait(false);
        var active = notepadWindows.FirstOrDefault(w => w.IsActive) ?? notepadWindows[0];

        return new ApplicationAgentContext
        {
            AgentId = AgentId,
            ProcessName = active.ProcessName,
            WindowTitle = active.Title,
            IsActive = active.IsActive,
            Properties = new Dictionary<string, string>
            {
                ["openDocumentCount"] = notepadWindows.Count.ToString(),
                ["activeDocument"] = ExtractDocumentName(active.Title),
                ["recentDocuments"] = string.Join("; ", recent.Take(5))
            },
            Summary = $"Notepad: {notepadWindows.Count} open document(s). Active: {ExtractDocumentName(active.Title)}"
        };
    }

    public override async Task<IReadOnlyList<AgentRecommendation>> GetAgentRecommendationsAsync(CancellationToken cancellationToken = default)
    {
        var recent = await GetRecentDocumentsAsync(cancellationToken).ConfigureAwait(false);
        var recommendations = new List<AgentRecommendation>();

        if (recent.Count >= 3)
        {
            recommendations.Add(CreateRecommendation(AgentId, "Productivity",
                "Frequent Notepad usage detected",
                $"You've worked with {recent.Count} documents recently. Consider pinning frequently used notes.",
                0.7));
        }

        recommendations.Add(CreateRecommendation(AgentId, "Automation",
            "Auto-save reminder for long editing sessions",
            "Draft automation: notify after extended Notepad session (approval required).",
            0.55));

        return recommendations;
    }

    public override Task<IReadOnlyList<DraftAutomationRule>> GetSuggestedAutomationsAsync(CancellationToken cancellationToken = default)
    {
        return Task.FromResult<IReadOnlyList<DraftAutomationRule>>([
            new DraftAutomationRule
            {
                Name = "Notify when Notepad opens",
                Description = "Draft: Show notification when Notepad is opened",
                Trigger = new AutomationTriggerDefinition { TypeId = AutomationTypeIds.TriggerWindowOpened, Parameters = new() { ["processName"] = "notepad" } },
                Actions = [new AutomationActionDefinition { TypeId = AutomationTypeIds.ActionShowNotification, Parameters = new() { ["message"] = "Notepad opened" } }]
            }
        ]);
    }

    public override Task<IReadOnlyList<RuleTemplate>> GetRuleTemplatesAsync(CancellationToken cancellationToken = default)
    {
        return Task.FromResult<IReadOnlyList<RuleTemplate>>([
            new RuleTemplate
            {
                TemplateId = "notepad.bring-to-front",
                AgentId = AgentId,
                Name = "Bring Notepad to front on activation",
                Description = "Activate Notepad window when user switches to it",
                Category = "Notepad",
                DraftRule = new DraftAutomationRule
                {
                    Name = "Bring Notepad to front",
                    Trigger = new AutomationTriggerDefinition { TypeId = AutomationTypeIds.TriggerWindowActivated, Parameters = new() { ["processName"] = "notepad" } },
                    Actions = [new AutomationActionDefinition { TypeId = AutomationTypeIds.ActionBringToFront, Parameters = new() { ["processName"] = "notepad" } }]
                }
            }
        ]);
    }

    private async Task TrackDocumentAsync(string document, CancellationToken cancellationToken)
    {
        var key = $"notepad:{document}";
        await _memoryService.SaveMemoryAsync(AIMemoryKind.Application, key,
            JsonSerializer.Serialize(new { document, lastAccess = DateTime.UtcNow }),
            cancellationToken).ConfigureAwait(false);
    }

    private async Task<List<string>> GetRecentDocumentsAsync(CancellationToken cancellationToken)
    {
        var memories = await _memoryService.GetRecentMemoriesAsync(AIMemoryKind.Application, 50, cancellationToken).ConfigureAwait(false);
        return memories
            .Where(m => m.Key.StartsWith("notepad:", StringComparison.Ordinal))
            .OrderByDescending(m => m.UpdatedAtUtc)
            .Select(m => m.Key["notepad:".Length..])
            .Distinct()
            .ToList();
    }

    private static string ExtractDocumentName(string title)
    {
        if (string.IsNullOrWhiteSpace(title))
            return "Untitled";

        return title.EndsWith(" - Notepad", StringComparison.OrdinalIgnoreCase)
            ? title[..^" - Notepad".Length].Trim()
            : title;
    }
}
