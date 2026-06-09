using System.Collections.ObjectModel;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinSpark.Domain.Interfaces.Agents;
using WinSpark.Domain.Interfaces.AI;
using WinSpark.Domain.Models.Agents;

namespace WinSpark.App.ViewModels;

public partial class MainViewModel
{
    private IApplicationAgentManager _agentManager = null!;
    private IAgentHealthMonitoring _agentHealthMonitoring = null!;
    private IWorkflowDetectionEngine _workflowEngine = null!;
    private IRuleTemplateLibrary _ruleTemplateLibrary = null!;
    private IAgentRegistry _agentRegistry = null!;
    private IAISafetyService _agentSafetyService = null!;

    [ObservableProperty] private string _agentsStatus = "Agents not loaded.";
    [ObservableProperty] private string _activeAgentContext = "No active agent context.";
    [ObservableProperty] private string _productivityScore = "—";
    [ObservableProperty] private string _selectedTemplatePreview = string.Empty;
    [ObservableProperty] private AgentItemViewModel? _selectedAgent;

    public ObservableCollection<AgentItemViewModel> InstalledAgents { get; } = [];
    public ObservableCollection<AgentHealthItemViewModel> AgentHealthItems { get; } = [];
    public ObservableCollection<AgentRecommendationItemViewModel> AgentRecommendations { get; } = [];
    public ObservableCollection<WorkflowItemViewModel> DetectedWorkflows { get; } = [];
    public ObservableCollection<RuleTemplateItemViewModel> RuleTemplates { get; } = [];
    public ObservableCollection<DraftAutomationItemViewModel> SuggestedAutomations { get; } = [];

    private void InitializeAgents(
        IApplicationAgentManager agentManager,
        IAgentHealthMonitoring agentHealthMonitoring,
        IWorkflowDetectionEngine workflowEngine,
        IRuleTemplateLibrary ruleTemplateLibrary,
        IAgentRegistry agentRegistry,
        IAISafetyService agentSafetyService)
    {
        _agentManager = agentManager;
        _agentHealthMonitoring = agentHealthMonitoring;
        _workflowEngine = workflowEngine;
        _ruleTemplateLibrary = ruleTemplateLibrary;
        _agentRegistry = agentRegistry;
        _agentSafetyService = agentSafetyService;
    }

    private async Task InitializeAgentsAsync()
    {
        await RefreshInstalledAgentsAsync().ConfigureAwait(false);
        await RefreshAgentHealthAsync().ConfigureAwait(false);
        await _dispatcher.InvokeAsync(() => AgentsStatus = "Application agents loaded.");
    }

    [RelayCommand]
    private async Task RefreshInstalledAgentsAsync()
    {
        var agents = _agentManager.GetAgents();
        var packages = _agentRegistry.GetInstalledPackages();

        await _dispatcher.InvokeAsync(() =>
        {
            InstalledAgents.Clear();
            foreach (var agent in agents)
            {
                var pkg = packages.FirstOrDefault(p => p.AgentId == agent.AgentId);
                InstalledAgents.Add(new AgentItemViewModel
                {
                    AgentId = agent.AgentId,
                    DisplayName = agent.DisplayName,
                    Version = agent.Version,
                    Description = agent.Description,
                    IsEnabled = agent.IsEnabled,
                    IsBuiltIn = pkg?.IsBuiltIn ?? true,
                    SupportedProcesses = string.Join(", ", agent.SupportedProcessNames)
                });
            }
        });
    }

    [RelayCommand]
    private async Task RefreshAgentHealthAsync()
    {
        var health = await _agentHealthMonitoring.CheckAllAgentsAsync().ConfigureAwait(false);
        await _dispatcher.InvokeAsync(() =>
        {
            AgentHealthItems.Clear();
            foreach (var h in health)
            {
                AgentHealthItems.Add(new AgentHealthItemViewModel
                {
                    AgentId = h.AgentId,
                    IsHealthy = h.IsHealthy,
                    Message = h.Message,
                    LatencyMs = h.Latency?.TotalMilliseconds ?? 0
                });
            }
            AgentsStatus = $"Health check: {health.Count(h => h.IsHealthy)}/{health.Count} healthy.";
        });
    }

    [RelayCommand]
    private async Task RefreshAgentRecommendationsAsync()
    {
        var recs = await _agentManager.GetAllRecommendationsAsync().ConfigureAwait(false);
        await _dispatcher.InvokeAsync(() =>
        {
            AgentRecommendations.Clear();
            foreach (var r in recs)
            {
                AgentRecommendations.Add(new AgentRecommendationItemViewModel
                {
                    Id = r.Id,
                    AgentId = r.AgentId,
                    Category = r.Category,
                    Title = r.Title,
                    Description = r.Description,
                    Confidence = r.Confidence
                });
            }
        });
    }

    [RelayCommand]
    private async Task RefreshDetectedWorkflowsAsync()
    {
        var workflows = await _workflowEngine.GetRecentWorkflowsAsync(15).ConfigureAwait(false);
        await _dispatcher.InvokeAsync(() =>
        {
            DetectedWorkflows.Clear();
            foreach (var w in workflows)
            {
                DetectedWorkflows.Add(new WorkflowItemViewModel
                {
                    WorkflowId = w.WorkflowId,
                    Name = w.Name,
                    Steps = string.Join(" → ", w.Steps),
                    OccurrenceCount = w.OccurrenceCount,
                    Confidence = w.Confidence
                });
            }
        });
    }

    [RelayCommand]
    private async Task RefreshRuleTemplatesAsync()
    {
        var templates = await _ruleTemplateLibrary.GetAllTemplatesAsync().ConfigureAwait(false);
        await _dispatcher.InvokeAsync(() =>
        {
            RuleTemplates.Clear();
            foreach (var t in templates)
            {
                RuleTemplates.Add(new RuleTemplateItemViewModel
                {
                    TemplateId = t.TemplateId,
                    AgentId = t.AgentId,
                    Name = t.Name,
                    Description = t.Description,
                    Category = t.Category
                });
            }
        });
    }

    [RelayCommand]
    private async Task RefreshSuggestedAutomationsAsync()
    {
        var drafts = await _agentManager.GetAllSuggestedAutomationsAsync().ConfigureAwait(false);
        await _dispatcher.InvokeAsync(() =>
        {
            SuggestedAutomations.Clear();
            foreach (var d in drafts)
            {
                SuggestedAutomations.Add(new DraftAutomationItemViewModel
                {
                    Name = d.Name,
                    Description = d.Description,
                    Preview = JsonSerializer.Serialize(d, new JsonSerializerOptions { WriteIndented = true })
                });
            }
        });
    }

    [RelayCommand]
    private async Task ExtractActiveAgentContextAsync()
    {
        var context = await _agentManager.ExtractContextForActiveAppAsync().ConfigureAwait(false);
        await _dispatcher.InvokeAsync(() =>
            ActiveAgentContext = context?.Summary ?? "No application agent matched the active window.");

        if (context?.Properties.TryGetValue("productivityScore", out var score) == true)
            await _dispatcher.InvokeAsync(() => ProductivityScore = $"{double.Parse(score):P0}");
    }

    [RelayCommand]
    private async Task ViewRuleTemplateAsync(RuleTemplateItemViewModel? template)
    {
        if (template is null) return;
        var full = await _ruleTemplateLibrary.GetTemplateAsync(template.TemplateId).ConfigureAwait(false);
        await _dispatcher.InvokeAsync(() =>
            SelectedTemplatePreview = full is not null
                ? JsonSerializer.Serialize(full.DraftRule, new JsonSerializerOptions { WriteIndented = true })
                : string.Empty);
    }

    [RelayCommand]
    private async Task ApproveAgentAutomationAsync(DraftAutomationItemViewModel? draft)
    {
        if (draft is null) return;

        var parsed = TryParseDraftFromPreview(draft.Preview);
        if (parsed is null)
        {
            await _dispatcher.InvokeAsync(() => AgentsStatus = $"Failed to parse draft '{draft.Name}'.");
            return;
        }

        var result = await ApproveAndExecuteDraftAsync(parsed, "agent.automation.approved", "Agent", _agentSafetyService).ConfigureAwait(false);
        await _dispatcher.InvokeAsync(() => AgentsStatus = result.Success
            ? $"Draft '{draft.Name}' approved. Rule {result.RuleId} created, enabled, executed, and verified."
            : $"Draft '{draft.Name}' approved but execution failed: {result.ExecutionMessage}");
    }

    [RelayCommand]
    private async Task RefreshAllAgentsDataAsync()
    {
        await RefreshInstalledAgentsAsync().ConfigureAwait(false);
        await RefreshAgentHealthAsync().ConfigureAwait(false);
        await RefreshAgentRecommendationsAsync().ConfigureAwait(false);
        await RefreshDetectedWorkflowsAsync().ConfigureAwait(false);
        await RefreshRuleTemplatesAsync().ConfigureAwait(false);
        await RefreshSuggestedAutomationsAsync().ConfigureAwait(false);
        await ExtractActiveAgentContextAsync().ConfigureAwait(false);
    }

    private const string ProductivityAgentId = "productivity-agent";
}

public sealed class AgentItemViewModel
{
    public string AgentId { get; init; } = string.Empty;
    public string DisplayName { get; init; } = string.Empty;
    public string Version { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public bool IsEnabled { get; init; }
    public bool IsBuiltIn { get; init; }
    public string SupportedProcesses { get; init; } = string.Empty;
}

public sealed class AgentHealthItemViewModel
{
    public string AgentId { get; init; } = string.Empty;
    public bool IsHealthy { get; init; }
    public string Message { get; init; } = string.Empty;
    public double LatencyMs { get; init; }
}

public sealed class AgentRecommendationItemViewModel
{
    public string Id { get; init; } = string.Empty;
    public string AgentId { get; init; } = string.Empty;
    public string Category { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public double Confidence { get; init; }
}

public sealed class WorkflowItemViewModel
{
    public string WorkflowId { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string Steps { get; init; } = string.Empty;
    public int OccurrenceCount { get; init; }
    public double Confidence { get; init; }
}

public sealed class RuleTemplateItemViewModel
{
    public string TemplateId { get; init; } = string.Empty;
    public string AgentId { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public string Category { get; init; } = string.Empty;
}

public sealed class DraftAutomationItemViewModel
{
    public string Name { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public string Preview { get; init; } = string.Empty;
}
