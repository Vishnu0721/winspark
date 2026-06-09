using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinSpark.AI.Services;
using WinSpark.Domain.Constants;
using WinSpark.Domain.Entities;
using WinSpark.Domain.Interfaces.AI;
using WinSpark.Domain.Interfaces.Repositories;
using WinSpark.Domain.Models.AI;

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

    [ObservableProperty] private bool _aiEnabled = true;
    [ObservableProperty] private string _selectedAiProviderId = LocalLlmProviderId;
    [ObservableProperty] private string _aiApiKey = string.Empty;
    [ObservableProperty] private string _aiDefaultModel = string.Empty;
    [ObservableProperty] private int _aiMaxTokens = WinSparkConstants.DefaultAiMaxTokens;
    [ObservableProperty] private int _aiRateLimitPerMinute = WinSparkConstants.DefaultAiRateLimitPerMinute;
    [ObservableProperty] private bool _aiAllowSensitiveData;
    [ObservableProperty] private string _aiStatus = "AI settings not loaded.";
    [ObservableProperty] private string _aiContextSummary = "No context captured yet.";
    [ObservableProperty] private string _naturalLanguageInput = string.Empty;
    [ObservableProperty] private string _intentResult = string.Empty;
    [ObservableProperty] private string _draftRulePreview = string.Empty;
    [ObservableProperty] private int _aiTotalRequests;
    [ObservableProperty] private int _aiTotalTokens;
    [ObservableProperty] private decimal _aiTotalCost;

    public ObservableCollection<AIProviderItemViewModel> AiProviders { get; } = [];
    public ObservableCollection<AIRecommendationItemViewModel> AiRecommendations { get; } = [];
    public ObservableCollection<AIEventAnalysisItemViewModel> AiEventAnalyses { get; } = [];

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
        IIntentHistoryRepository intentHistoryRepository)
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

        AiAllowSensitiveData = _aiSafetyService.AllowSensitiveDataInPrompts;
        AiDefaultModel = await _settingsRepository.GetValueAsync(WinSparkConstants.SettingsAiDefaultModel).ConfigureAwait(false) ?? string.Empty;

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
        await _dispatcher.InvokeAsync(() => AiStatus = "AI settings loaded.");
    }

    [RelayCommand]
    private async Task SaveAiSettingsAsync()
    {
        await _aiGateway.SetEnabledAsync(AiEnabled).ConfigureAwait(false);
        await _aiGateway.SetActiveProviderAsync(SelectedAiProviderId).ConfigureAwait(false);
        await _settingsRepository.SetValueAsync(WinSparkConstants.SettingsAiDefaultModel, AiDefaultModel).ConfigureAwait(false);
        await _settingsRepository.SetValueAsync(WinSparkConstants.SettingsAiMaxTokens, AiMaxTokens.ToString()).ConfigureAwait(false);
        await _settingsRepository.SetValueAsync(WinSparkConstants.SettingsAiRateLimitPerMinute, AiRateLimitPerMinute.ToString()).ConfigureAwait(false);
        await _settingsRepository.SetValueAsync(WinSparkConstants.SettingsAiAllowSensitiveData, AiAllowSensitiveData ? "true" : "false").ConfigureAwait(false);

        if (!string.IsNullOrWhiteSpace(AiApiKey))
        {
            var entity = await _aiProviderRepository.GetByProviderIdAsync(SelectedAiProviderId).ConfigureAwait(false);
            if (entity is not null)
            {
                entity.ApiKeyEncrypted = ApiKeyProtector.Protect(AiApiKey);
                entity.UpdatedAtUtc = DateTime.UtcNow;
                await _aiProviderRepository.UpsertAsync(entity).ConfigureAwait(false);
            }
        }

        await _dispatcher.InvokeAsync(() =>
        {
            AiApiKey = string.Empty;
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
        var summary = string.Join(" | ", health.Select(h => $"{h.ProviderId}: {(h.IsHealthy ? "OK" : "FAIL")}"));
        await _dispatcher.InvokeAsync(() => AiStatus = $"Health check: {summary}");
    }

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
