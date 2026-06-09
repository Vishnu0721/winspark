using System.Text.Json;
using System.Text.RegularExpressions;
using WinSpark.Domain.Constants;
using WinSpark.Domain.Enums;
using WinSpark.Domain.Interfaces.Agents;
using WinSpark.Domain.Interfaces.AI;
using WinSpark.Domain.Interfaces.Engines;
using WinSpark.Domain.Interfaces.Repositories;
using WinSpark.Domain.Models.Agents;
using WinSpark.Domain.Models.AI;
using WinSpark.Domain.Models.Automation;

namespace WinSpark.AI.Agents.Application;

public sealed class ExplorerAgent : ApplicationAgentBase
{
    public const string Id = "explorer-agent";

    private readonly IWindowDiscoveryEngine _discoveryEngine;
    private readonly IAIMemoryService _memoryService;

    public ExplorerAgent(
        IWindowDiscoveryEngine discoveryEngine,
        IAIMemoryService memoryService,
        IAISafetyService safetyService) : base(safetyService)
    {
        _discoveryEngine = discoveryEngine;
        _memoryService = memoryService;
    }

    public override string AgentId => Id;
    public override string DisplayName => "File Explorer Agent";
    public override string Description => "Understands File Explorer folders, recent paths, and file workflows.";
    public override string Version => "1.0.0";

    public override AgentCapabilities Capabilities => new()
    {
        Flags = AgentCapabilityFlags.ApplicationDetection | AgentCapabilityFlags.ContextExtraction |
                AgentCapabilityFlags.Recommendations | AgentCapabilityFlags.SuggestedAutomations |
                AgentCapabilityFlags.RuleTemplates,
        Features = ["Current Folder", "Recent Folders", "Frequent Folders", "Workflow Detection"]
    };

    public override IReadOnlyList<string> SupportedProcessNames { get; } = ["explorer", "Explorer"];

    public override async Task<ApplicationAgentContext> ExtractContextAsync(CancellationToken cancellationToken = default)
    {
        var snapshot = _discoveryEngine.CurrentSnapshot;
        var explorerWindow = snapshot?.Windows.FirstOrDefault(w => SupportsProcess(w.ProcessName));

        if (explorerWindow is null)
        {
            return new ApplicationAgentContext
            {
                AgentId = AgentId,
                ProcessName = "explorer",
                Summary = "File Explorer is not currently open."
            };
        }

        var folder = ExtractFolder(explorerWindow.Title);
        await TrackFolderAsync(folder, cancellationToken).ConfigureAwait(false);

        var recent = await GetRecentFoldersAsync(cancellationToken).ConfigureAwait(false);
        var frequent = await GetFrequentFoldersAsync(cancellationToken).ConfigureAwait(false);

        return new ApplicationAgentContext
        {
            AgentId = AgentId,
            ProcessName = explorerWindow.ProcessName,
            WindowTitle = explorerWindow.Title,
            IsActive = explorerWindow.IsActive,
            Properties = new Dictionary<string, string>
            {
                ["currentFolder"] = folder,
                ["recentFolders"] = string.Join("; ", recent.Take(5)),
                ["frequentFolders"] = string.Join("; ", frequent.Take(5))
            },
            Summary = $"Explorer: {folder}. {recent.Count} recent, {frequent.Count} frequent folders tracked."
        };
    }

    public override async Task<IReadOnlyList<AgentRecommendation>> GetAgentRecommendationsAsync(CancellationToken cancellationToken = default)
    {
        var frequent = await GetFrequentFoldersAsync(cancellationToken).ConfigureAwait(false);
        var recommendations = new List<AgentRecommendation>();

        foreach (var folder in frequent.Take(3))
        {
            recommendations.Add(CreateRecommendation(AgentId, "Shortcut",
                $"Frequently opened folder: {folder}",
                $"You open '{folder}' often. Consider a shortcut or automation to open it quickly.",
                0.75));
        }

        if (frequent.Count >= 2)
        {
            recommendations.Add(CreateRecommendation(AgentId, "Workflow",
                "File Explorer used heavily in this workflow",
                "Detected repeated folder navigation. A workflow automation may save time.",
                0.65));
        }

        return recommendations;
    }

    public override Task<IReadOnlyList<DraftAutomationRule>> GetSuggestedAutomationsAsync(CancellationToken cancellationToken = default)
    {
        var drafts = new List<DraftAutomationRule>
        {
            new()
            {
                Name = "Open Explorer on login",
                Description = "Draft: Open File Explorer when user starts work (requires approval)",
                Trigger = new AutomationTriggerDefinition { TypeId = AutomationTypeIds.TriggerProcessStarted, Parameters = new() { ["processName"] = "explorer" } },
                Actions = [new AutomationActionDefinition { TypeId = AutomationTypeIds.ActionShowNotification, Parameters = new() { ["message"] = "Explorer workflow started" } }]
            }
        };
        return Task.FromResult<IReadOnlyList<DraftAutomationRule>>(drafts);
    }

    public override Task<IReadOnlyList<RuleTemplate>> GetRuleTemplatesAsync(CancellationToken cancellationToken = default)
    {
        return Task.FromResult<IReadOnlyList<RuleTemplate>>([
            new RuleTemplate
            {
                TemplateId = "explorer.notify-opened",
                AgentId = AgentId,
                Name = "Notify when Explorer opens",
                Description = "Show notification when File Explorer is opened",
                Category = "Explorer",
                DraftRule = new DraftAutomationRule
                {
                    Name = "Notify when Explorer opens",
                    Trigger = new AutomationTriggerDefinition { TypeId = AutomationTypeIds.TriggerWindowOpened, Parameters = new() { ["processName"] = "explorer" } },
                    Actions = [new AutomationActionDefinition { TypeId = AutomationTypeIds.ActionShowNotification, Parameters = new() { ["message"] = "File Explorer opened" } }]
                }
            }
        ]);
    }

    private async Task TrackFolderAsync(string folder, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(folder))
            return;

        var key = $"folder:{folder}";
        var existing = await _memoryService.GetMemoryAsync(AIMemoryKind.Application, key, cancellationToken).ConfigureAwait(false);
        var count = 1;
        if (!string.IsNullOrEmpty(existing))
        {
            using var doc = JsonDocument.Parse(existing);
            if (doc.RootElement.TryGetProperty("count", out var c))
                count = c.GetInt32() + 1;
        }

        await _memoryService.SaveMemoryAsync(AIMemoryKind.Application, key,
            JsonSerializer.Serialize(new { folder, count, lastAccess = DateTime.UtcNow }),
            cancellationToken).ConfigureAwait(false);
    }

    private async Task<List<string>> GetRecentFoldersAsync(CancellationToken cancellationToken)
    {
        var memories = await _memoryService.GetRecentMemoriesAsync(AIMemoryKind.Application, 50, cancellationToken).ConfigureAwait(false);
        return memories
            .Where(m => m.Key.StartsWith("folder:", StringComparison.Ordinal))
            .OrderByDescending(m => m.UpdatedAtUtc)
            .Select(m => m.Key["folder:".Length..])
            .Distinct()
            .ToList();
    }

    private async Task<List<string>> GetFrequentFoldersAsync(CancellationToken cancellationToken)
    {
        var memories = await _memoryService.GetRecentMemoriesAsync(AIMemoryKind.Application, 100, cancellationToken).ConfigureAwait(false);
        return memories
            .Where(m => m.Key.StartsWith("folder:", StringComparison.Ordinal))
            .Select(m =>
            {
                try
                {
                    using var doc = JsonDocument.Parse(m.ContentJson);
                    var folder = m.Key["folder:".Length..];
                    var count = doc.RootElement.TryGetProperty("count", out var c) ? c.GetInt32() : 1;
                    return (folder, count);
                }
                catch { return (m.Key["folder:".Length..], 1); }
            })
            .GroupBy(x => x.Item1)
            .Select(g => (Folder: g.Key, Count: g.Max(x => x.Item2)))
            .OrderByDescending(x => x.Count)
            .Select(x => x.Folder)
            .ToList();
    }

    private static string ExtractFolder(string title)
    {
        if (string.IsNullOrWhiteSpace(title))
            return string.Empty;

        var match = Regex.Match(title, @"^[A-Z]:\\.+|^\\\\.+");
        if (match.Success)
            return match.Value.Trim();

        var parts = title.Split([" - "], StringSplitOptions.RemoveEmptyEntries);
        return parts.Length > 0 ? parts[0].Trim() : title;
    }
}
