using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinSpark.AI.Providers;
using WinSpark.AI.Services;
using WinSpark.Domain.Constants;
using WinSpark.Domain.Entities;
using WinSpark.Domain.Interfaces.AI;
using WinSpark.Domain.Interfaces.Repositories;
using WinSpark.Domain.Models.AI;
using WinSpark.Domain.Models.Automation;

namespace WinSpark.App.ViewModels;

public partial class MainViewModel
{
    private IAIGateway _aiGateway = null!;
    private IAISafetyService _aiSafetyService = null!;
    private IDesktopContextEngine _contextEngine = null!;
    private IIntentProcessor _intentProcessor = null!;
    private IRecommendationEngine _recommendationEngine = null!;
    private IEventAnalysisEngine _eventAnalysisEngine = null!;
    private IAIProviderRepository _aiProviderRepository = null!;
    private ISettingsRepository _settingsRepository = null!;
    private IIntentHistoryRepository _intentHistoryRepository = null!;
    private IDesktopContextService _desktopContextService = null!;
    private IWorkflowAnalysisService _workflowAnalysisService = null!;
    private IAiAutomationRecommendationService _aiAutomationRecommendationService = null!;

    [ObservableProperty] private bool _aiEnabled = true;
    [ObservableProperty] private string _selectedAiProviderId = Gpt55TurboProviderId;
    [ObservableProperty] private string _aiApiKey = string.Empty;
    [ObservableProperty] private string _aiDefaultModel = string.Empty;
    [ObservableProperty] private int _aiMaxTokens = WinSparkConstants.DefaultAiMaxTokens;
    [ObservableProperty] private int _aiRateLimitPerMinute = WinSparkConstants.DefaultAiRateLimitPerMinute;
    [ObservableProperty] private double _aiTemperature = 0.2;
    [ObservableProperty] private bool _aiAllowSensitiveData;
    [ObservableProperty] private string _aiStatus = "AI settings not loaded.";
    [ObservableProperty] private string _aiContextSummary = "No context captured yet.";
    [ObservableProperty] private string _naturalLanguageInput = string.Empty;
    [ObservableProperty] private string _intentResult = string.Empty;
    [ObservableProperty] private string _intentAiReasoning = string.Empty;
    [ObservableProperty] private string _draftRulePreview = string.Empty;
    [ObservableProperty] private int _aiTotalRequests;
    [ObservableProperty] private int _aiTotalTokens;
    [ObservableProperty] private decimal _aiTotalCost;

    public ObservableCollection<AIProviderItemViewModel> AiProviders { get; } = [];
    public ObservableCollection<AIRecommendationItemViewModel> AiRecommendations { get; } = [];
    public ObservableCollection<AiAutomationRecommendationItemViewModel> AiAutomationRecommendations { get; } = [];
    public ObservableCollection<WorkflowInsightItemViewModel> AiWorkflowInsights { get; } = [];
    public ObservableCollection<AIEventAnalysisItemViewModel> AiEventAnalyses { get; } = [];

    private const string Gpt55TurboProviderId = "gpt55-turbo";
    private const string LocalLlmProviderId = "local";

    private void InitializeAi(
        IAIGateway aiGateway,
        IAISafetyService aiSafetyService,
        IDesktopContextEngine contextEngine,
        IIntentProcessor intentProcessor,
        IRecommendationEngine recommendationEngine,
        IEventAnalysisEngine eventAnalysisEngine,
        IAIProviderRepository aiProviderRepository,
        ISettingsRepository settingsRepository,
        IIntentHistoryRepository intentHistoryRepository,
        IDesktopContextService desktopContextService,
        IWorkflowAnalysisService workflowAnalysisService,
        IAiAutomationRecommendationService aiAutomationRecommendationService)
    {
        _aiGateway = aiGateway;
        _aiSafetyService = aiSafetyService;
        _contextEngine = contextEngine;
        _intentProcessor = intentProcessor;
        _recommendationEngine = recommendationEngine;
        _eventAnalysisEngine = eventAnalysisEngine;
        _aiProviderRepository = aiProviderRepository;
        _settingsRepository = settingsRepository;
        _intentHistoryRepository = intentHistoryRepository;
        _desktopContextService = desktopContextService;
        _workflowAnalysisService = workflowAnalysisService;
        _aiAutomationRecommendationService = aiAutomationRecommendationService;
    }

    private async Task InitializeAiAsync()
    {
        AiEnabled = _aiGateway.IsEnabled;
        SelectedAiProviderId = _aiGateway.ActiveProviderId ?? LocalLlmProviderId;

        var maxTokens = await _settingsRepository.GetValueAsync(WinSparkConstants.SettingsAiMaxTokens).ConfigureAwait(false);
        if (int.TryParse(maxTokens, out var mt))
            AiMaxTokens = mt;

        var rateLimit = await _settingsRepository.GetValueAsync(WinSparkConstants.SettingsAiRateLimitPerMinute).ConfigureAwait(false);
        if (int.TryParse(rateLimit, out var rl))
            AiRateLimitPerMinute = rl;

        var temperature = await _settingsRepository.GetValueAsync(WinSparkConstants.SettingsAiTemperature).ConfigureAwait(false);
        if (double.TryParse(temperature, out var temp))
            AiTemperature = temp;

        AiAllowSensitiveData = _aiSafetyService.AllowSensitiveDataInPrompts;
        var savedModel = await _settingsRepository.GetValueAsync(WinSparkConstants.SettingsAiDefaultModel).ConfigureAwait(false);
        AiDefaultModel = string.IsNullOrWhiteSpace(savedModel) ? "gpt-5.5" : NormalizeGpt55Model(savedModel);

        var providers = await _aiProviderRepository.GetAllAsync().ConfigureAwait(false);
        await _dispatcher.InvokeAsync(() =>
        {
            AiProviders.Clear();
            foreach (var p in providers)
            {
                AiProviders.Add(new AIProviderItemViewModel
                {
                    ProviderId = p.ProviderId,
                    DisplayName = p.DisplayName,
                    ProviderKind = p.ProviderKind,
                    IsEnabled = p.IsEnabled,
                    DefaultModel = p.DefaultModel
                });
            }
        });

        await RefreshAiMetricsAsync().ConfigureAwait(false);
        await RefreshAiRecommendationsAsync().ConfigureAwait(false);
        await RefreshAiWorkflowInsightsAsync().ConfigureAwait(false);
        await _dispatcher.InvokeAsync(() => AiStatus = "AI settings loaded.");
    }

    [RelayCommand]
    private async Task SaveAiSettingsAsync()
    {
        await _aiGateway.SetEnabledAsync(AiEnabled).ConfigureAwait(false);
        await _aiGateway.SetActiveProviderAsync(SelectedAiProviderId).ConfigureAwait(false);
        var normalizedModel = NormalizeGpt55Model(AiDefaultModel);
        await _settingsRepository.SetValueAsync(WinSparkConstants.SettingsAiDefaultModel, normalizedModel).ConfigureAwait(false);
        await _settingsRepository.SetValueAsync(WinSparkConstants.SettingsAiMaxTokens, AiMaxTokens.ToString()).ConfigureAwait(false);
        await _settingsRepository.SetValueAsync(WinSparkConstants.SettingsAiRateLimitPerMinute, AiRateLimitPerMinute.ToString()).ConfigureAwait(false);
        await _settingsRepository.SetValueAsync(WinSparkConstants.SettingsAiTemperature, AiTemperature.ToString(System.Globalization.CultureInfo.InvariantCulture)).ConfigureAwait(false);
        await _settingsRepository.SetValueAsync(WinSparkConstants.SettingsAiAllowSensitiveData, AiAllowSensitiveData ? "true" : "false").ConfigureAwait(false);

        if (!string.IsNullOrWhiteSpace(AiApiKey))
        {
            var entity = await _aiProviderRepository.GetByProviderIdAsync(SelectedAiProviderId).ConfigureAwait(false)
                         ?? new AIProviderEntity
                         {
                             ProviderId = SelectedAiProviderId,
                             DisplayName = SelectedAiProviderId,
                             ProviderKind = "OpenAI",
                             IsEnabled = true,
                             BaseUrl = "https://api.openai.com/v1",
                             DefaultModel = normalizedModel,
                             Priority = 0,
                             CreatedAtUtc = DateTime.UtcNow
                         };
            entity.ApiKeyEncrypted = ApiKeyProtector.Protect(AiApiKey);
            entity.DefaultModel = normalizedModel;
            entity.IsEnabled = true;
            entity.UpdatedAtUtc = DateTime.UtcNow;
            await _aiProviderRepository.UpsertAsync(entity).ConfigureAwait(false);

            if (string.Equals(SelectedAiProviderId, Gpt55TurboProviderId, StringComparison.OrdinalIgnoreCase))
            {
                var openAi = await _aiProviderRepository.GetByProviderIdAsync(OpenAIProvider.Id).ConfigureAwait(false)
                             ?? new AIProviderEntity
                             {
                                 ProviderId = OpenAIProvider.Id,
                                 DisplayName = "OpenAI",
                                 ProviderKind = "OpenAI",
                                 BaseUrl = "https://api.openai.com/v1",
                                 Priority = 1,
                                 CreatedAtUtc = DateTime.UtcNow
                             };
                openAi.ApiKeyEncrypted = entity.ApiKeyEncrypted;
                openAi.DefaultModel = "gpt-4o-mini";
                openAi.IsEnabled = true;
                openAi.UpdatedAtUtc = DateTime.UtcNow;
                await _aiProviderRepository.UpsertAsync(openAi).ConfigureAwait(false);
            }
        }
        else
        {
            var entity = await _aiProviderRepository.GetByProviderIdAsync(SelectedAiProviderId).ConfigureAwait(false);
            if (entity is not null)
            {
                entity.DefaultModel = normalizedModel;
                entity.UpdatedAtUtc = DateTime.UtcNow;
                await _aiProviderRepository.UpsertAsync(entity).ConfigureAwait(false);
            }
        }

        await _dispatcher.InvokeAsync(() =>
        {
            AiApiKey = string.Empty;
            AiDefaultModel = normalizedModel;
            AiStatus = "AI settings saved.";
        });
    }

    [RelayCommand]
    private async Task RefreshAiContextAsync()
    {
        var context = await _contextEngine.BuildCurrentContextAsync().ConfigureAwait(false);
        await _contextEngine.SaveSnapshotAsync(context).ConfigureAwait(false);
        await _dispatcher.InvokeAsync(() => AiContextSummary = context.Summary);
    }

    [RelayCommand]
    private async Task ProcessNaturalLanguageIntentAsync()
    {
        var result = await _intentProcessor.ProcessIntentAsync(NaturalLanguageInput).ConfigureAwait(false);
        _pendingIntentDraftRule = result.DraftRule;
        await _dispatcher.InvokeAsync(() =>
        {
            IntentResult = result.Success
                ? $"Draft ready (approval required): {result.InterpretedIntent}"
                : result.ErrorMessage ?? "Failed to process intent.";
            IntentAiReasoning = result.AiReasoning ?? string.Empty;
            DraftRulePreview = result.DraftRule is not null
                ? System.Text.Json.JsonSerializer.Serialize(result.DraftRule, new System.Text.Json.JsonSerializerOptions { WriteIndented = true })
                : string.Empty;
        });
    }

    [RelayCommand]
    private async Task ApproveDraftRuleAsync()
    {
        var draft = _pendingIntentDraftRule;
        if (draft is null && !string.IsNullOrWhiteSpace(DraftRulePreview))
        {
            draft = System.Text.Json.JsonSerializer.Deserialize<DraftAutomationRule>(DraftRulePreview, new System.Text.Json.JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true
            });
        }

        if (draft is null)
        {
            await _dispatcher.InvokeAsync(() => IntentResult = "No draft rule available to approve. Process an intent first.");
            return;
        }

        var result = await ApproveAndExecuteDraftAsync(draft, "intent.approved", "Intent", _aiSafetyService).ConfigureAwait(false);

        var history = await _intentHistoryRepository.GetRecentAsync(1).ConfigureAwait(false);
        if (history.Count > 0)
            await _intentHistoryRepository.MarkApprovedAsync(history[0].Id).ConfigureAwait(false);

        _pendingIntentDraftRule = null;
        await _dispatcher.InvokeAsync(() => IntentResult = result.Success
            ? $"Draft rule approved. Rule {result.RuleId} created, enabled, executed, and verified."
            : $"Draft approved but execution failed: {result.ExecutionMessage}");
    }

    [RelayCommand]
    private async Task RefreshAiRecommendationsAsync()
    {
        var items = await _recommendationEngine.GetRecommendationsAsync().ConfigureAwait(false);
        await _dispatcher.InvokeAsync(() =>
        {
            AiRecommendations.Clear();
            foreach (var item in items)
            {
                AiRecommendations.Add(new AIRecommendationItemViewModel
                {
                    Id = item.Id,
                    Category = item.Category.ToString(),
                    Title = item.Title,
                    Description = item.Description,
                    Confidence = item.Confidence
                });
            }
        });
    }

    [RelayCommand]
    private async Task RefreshAiEventAnalysisAsync()
    {
        var analyses = await _eventAnalysisEngine.AnalyzeRecentEventsAsync(15).ConfigureAwait(false);
        await _dispatcher.InvokeAsync(() =>
        {
            AiEventAnalyses.Clear();
            foreach (var a in analyses)
            {
                AiEventAnalyses.Add(new AIEventAnalysisItemViewModel
                {
                    EventType = a.EventType,
                    ProcessName = a.ProcessName,
                    WindowTitle = a.WindowTitle,
                    ImportanceScore = a.ImportanceScore,
                    PriorityScore = a.PriorityScore,
                    ContextSummary = a.ContextSummary,
                    SuggestedActions = string.Join("; ", a.SuggestedActions)
                });
            }
        });
    }

    [RelayCommand]
    private async Task CheckAiProviderHealthAsync()
    {
        var health = await _aiGateway.CheckAllProvidersHealthAsync().ConfigureAwait(false);
        var active = health.FirstOrDefault(h => string.Equals(h.ProviderId, SelectedAiProviderId, StringComparison.OrdinalIgnoreCase));
        var summary = string.Join(" | ", health.Select(h => $"{h.ProviderId}: {(h.IsHealthy ? "OK" : "FAIL")}"));
        var detail = active is { IsHealthy: false } && !string.IsNullOrWhiteSpace(active.Message)
            ? $" Active provider error: {active.Message}"
            : string.Empty;
        await _dispatcher.InvokeAsync(() => AiStatus = $"Health check: {summary}.{detail}");
    }

    private static string NormalizeGpt55Model(string model) =>
        model.Trim() switch
        {
            "gpt-5.5-turbo" or "gpt55-turbo" => "gpt-5.5",
            _ => model.Trim()
        };

    [RelayCommand]
    private async Task RefreshAiMetricsAsync()
    {
        var usage = await _aiGateway.GetUsageSummaryAsync().ConfigureAwait(false);
        await _dispatcher.InvokeAsync(() =>
        {
            AiTotalRequests = usage.TotalRequests;
            AiTotalTokens = usage.TotalPromptTokens + usage.TotalCompletionTokens;
            AiTotalCost = usage.TotalEstimatedCostUsd;
        });
    }

    [RelayCommand]
    private async Task DismissAiRecommendationAsync(AIRecommendationItemViewModel? item)
    {
        if (item is null) return;
        await _recommendationEngine.DismissRecommendationAsync(item.Id).ConfigureAwait(false);
        await RefreshAiRecommendationsAsync().ConfigureAwait(false);
    }

    [RelayCommand]
    private async Task GenerateAiAutomationRecommendationsAsync()
    {
        await _dispatcher.InvokeAsync(() => AiStatus = "Generating AI automation recommendations...");
        var items = await _aiAutomationRecommendationService.GenerateRecommendationsAsync().ConfigureAwait(false);
        await _dispatcher.InvokeAsync(() =>
        {
            AiAutomationRecommendations.Clear();
            foreach (var item in items)
            {
                AiAutomationRecommendations.Add(new AiAutomationRecommendationItemViewModel
                {
                    Id = item.Id,
                    Title = item.Title,
                    Explanation = item.Explanation,
                    Confidence = item.Confidence,
                    AiReasoning = item.AiReasoning ?? string.Empty,
                    DraftRule = item.DraftRule
                });
            }

            AiStatus = items.Count > 0
                ? $"Generated {items.Count} AI automation recommendation(s)."
                : "No recommendations generated. Ensure AI is enabled and API key is configured.";
        });
    }

    [RelayCommand]
    private async Task CreateRuleFromAiRecommendationAsync(AiAutomationRecommendationItemViewModel? item)
    {
        if (item?.DraftRule is null)
        {
            await _dispatcher.InvokeAsync(() => AiStatus = "Selected recommendation has no draft rule.");
            return;
        }

        _pendingIntentDraftRule = item.DraftRule;
        await _dispatcher.InvokeAsync(() =>
        {
            DraftRulePreview = System.Text.Json.JsonSerializer.Serialize(item.DraftRule, new System.Text.Json.JsonSerializerOptions { WriteIndented = true });
            IntentResult = $"Draft loaded from recommendation: {item.Title} (approval required)";
            IntentAiReasoning = item.AiReasoning;
        });
    }

    [RelayCommand]
    private async Task AnalyzeWorkflowsAsync()
    {
        await _dispatcher.InvokeAsync(() => AiStatus = "Analyzing desktop workflows...");
        var insights = await _workflowAnalysisService.AnalyzeRecentActivityAsync(100).ConfigureAwait(false);
        await _dispatcher.InvokeAsync(() =>
        {
            AiWorkflowInsights.Clear();
            foreach (var w in insights)
            {
                AiWorkflowInsights.Add(new WorkflowInsightItemViewModel
                {
                    InsightId = w.InsightId,
                    Name = w.Name,
                    Description = w.Description,
                    Confidence = w.Confidence,
                    Steps = string.Join(" → ", w.Steps),
                    Occurrences = w.Occurrences,
                    AiReasoning = w.AiReasoning ?? string.Empty
                });
            }

            AiStatus = insights.Count > 0
                ? $"Detected {insights.Count} workflow pattern(s)."
                : "No workflow patterns detected yet. Use more applications to build history.";
        });
    }

    [RelayCommand]
    private async Task RefreshAiWorkflowInsightsAsync()
    {
        var stored = await _workflowAnalysisService.GetStoredInsightsAsync(20).ConfigureAwait(false);
        await _dispatcher.InvokeAsync(() =>
        {
            AiWorkflowInsights.Clear();
            foreach (var w in stored)
            {
                AiWorkflowInsights.Add(new WorkflowInsightItemViewModel
                {
                    InsightId = w.InsightId,
                    Name = w.Name,
                    Description = w.Description,
                    Confidence = w.Confidence,
                    Steps = string.Join(" → ", w.Steps),
                    Occurrences = w.Occurrences,
                    AiReasoning = w.AiReasoning ?? string.Empty
                });
            }
        });
    }

    [RelayCommand]
    private async Task AnalyzeDesktopContextAsync()
    {
        var intel = await _desktopContextService.AnalyzeActiveApplicationAsync().ConfigureAwait(false);
        await _dispatcher.InvokeAsync(() =>
        {
            AiContextSummary = string.IsNullOrWhiteSpace(intel.Summary)
                ? $"{intel.ApplicationType}: {intel.BusinessPurpose} ({intel.Confidence:P0})"
                : intel.Summary;
        });
    }
}

public sealed class AIProviderItemViewModel
{
    public string ProviderId { get; init; } = string.Empty;
    public string DisplayName { get; init; } = string.Empty;
    public string ProviderKind { get; init; } = string.Empty;
    public bool IsEnabled { get; init; }
    public string DefaultModel { get; init; } = string.Empty;
}

public sealed class AIRecommendationItemViewModel
{
    public string Id { get; init; } = string.Empty;
    public string Category { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public double Confidence { get; init; }
}

public sealed class AIEventAnalysisItemViewModel
{
    public string EventType { get; init; } = string.Empty;
    public string ProcessName { get; init; } = string.Empty;
    public string WindowTitle { get; init; } = string.Empty;
    public double ImportanceScore { get; init; }
    public double PriorityScore { get; init; }
    public string ContextSummary { get; init; } = string.Empty;
    public string SuggestedActions { get; init; } = string.Empty;
}

public sealed class AiAutomationRecommendationItemViewModel
{
    public string Id { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public string Explanation { get; init; } = string.Empty;
    public double Confidence { get; init; }
    public string AiReasoning { get; init; } = string.Empty;
    public DraftAutomationRule? DraftRule { get; init; }
}

public sealed class WorkflowInsightItemViewModel
{
    public string InsightId { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public double Confidence { get; init; }
    public string Steps { get; init; } = string.Empty;
    public int Occurrences { get; init; }
    public string AiReasoning { get; init; } = string.Empty;
}
