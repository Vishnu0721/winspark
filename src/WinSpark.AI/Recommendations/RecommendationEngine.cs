using System.Text.Json;
using WinSpark.Domain.Enums;
using WinSpark.Domain.Interfaces.AI;
using WinSpark.Domain.Interfaces.Repositories;
using WinSpark.Domain.Models.AI;
using WinSpark.Domain.Models.Automation;

namespace WinSpark.AI.Recommendations;

public sealed class RecommendationEngine : IRecommendationEngine
{
    private readonly IApplicationKnowledgeProfileService _profileService;
    private readonly IRecommendationRepository _recommendationRepository;
    private readonly IAIMemoryRepository _memoryRepository;

    public RecommendationEngine(
        IApplicationKnowledgeProfileService profileService,
        IRecommendationRepository recommendationRepository,
        IAIMemoryRepository memoryRepository)
    {
        _profileService = profileService;
        _recommendationRepository = recommendationRepository;
        _memoryRepository = memoryRepository;
    }

    public string EngineId => "winspark-recommendation-engine";

    public async Task<IReadOnlyList<RecommendationItem>> GetRecommendationsAsync(AutomationContext? context = null, CancellationToken cancellationToken = default)
    {
        var stored = await _recommendationRepository.GetActiveAsync(20, cancellationToken).ConfigureAwait(false);
        if (stored.Count > 0)
        {
            return stored.Select(s => new RecommendationItem
            {
                Id = s.RecommendationId,
                Category = Enum.TryParse<RecommendationCategory>(s.Category, out var cat) ? cat : RecommendationCategory.Productivity,
                Title = s.Title,
                Description = s.Description,
                Confidence = s.Confidence,
                SuggestedRuleJson = s.SuggestedRuleJson,
                GeneratedAtUtc = s.GeneratedAtUtc
            }).ToList();
        }

        var generated = await GenerateFromProfilesAsync(cancellationToken).ConfigureAwait(false);
        foreach (var item in generated)
        {
            await _recommendationRepository.InsertAsync(new Domain.Entities.RecommendationEntity
            {
                RecommendationId = item.Id,
                Category = item.Category.ToString(),
                Title = item.Title,
                Description = item.Description,
                Confidence = item.Confidence,
                SuggestedRuleJson = item.SuggestedRuleJson,
                GeneratedAtUtc = item.GeneratedAtUtc
            }, cancellationToken).ConfigureAwait(false);
        }

        return generated;
    }

    public async Task DismissRecommendationAsync(string recommendationId, CancellationToken cancellationToken = default)
    {
        await _recommendationRepository.DismissAsync(recommendationId, cancellationToken).ConfigureAwait(false);
        await _memoryRepository.UpsertAsync(new Domain.Entities.AIMemoryEntity
        {
            MemoryKind = AIMemoryKind.Recommendation.ToString(),
            Key = recommendationId,
            ContentJson = JsonSerializer.Serialize(new { dismissed = true, at = DateTime.UtcNow }),
            CreatedAtUtc = DateTime.UtcNow,
            UpdatedAtUtc = DateTime.UtcNow
        }, cancellationToken).ConfigureAwait(false);
    }

    private async Task<IReadOnlyList<RecommendationItem>> GenerateFromProfilesAsync(CancellationToken cancellationToken)
    {
        var profiles = await _profileService.GetAllProfilesAsync(cancellationToken).ConfigureAwait(false);
        var recommendations = new List<RecommendationItem>();

        foreach (var profile in profiles)
        {
            var morningUsage = profile.UsageStatistics.HourlyUsage
                .Where(kv => int.TryParse(kv.Key, out var h) && h >= 6 && h <= 10)
                .Sum(kv => kv.Value);

            if (morningUsage >= 3)
            {
                recommendations.Add(new RecommendationItem
                {
                    Category = RecommendationCategory.Workflow,
                    Title = $"{profile.FriendlyName} opened frequently every morning",
                    Description = $"Detected {morningUsage} morning activations. Consider automating your morning workflow with {profile.FriendlyName}.",
                    Confidence = Math.Min(0.95, 0.5 + morningUsage * 0.05)
                });
            }

            if (profile.ObservedPatterns.Count >= 5)
            {
                recommendations.Add(new RecommendationItem
                {
                    Category = RecommendationCategory.Automation,
                    Title = $"Repeated patterns detected in {profile.FriendlyName}",
                    Description = $"User repeatedly performs similar actions in {profile.FriendlyName}. {profile.ObservedPatterns.Count} patterns observed.",
                    Confidence = 0.7,
                    SuggestedRuleJson = JsonSerializer.Serialize(new DraftAutomationRule
                    {
                        Name = $"Auto workflow for {profile.ProcessName}",
                        Description = "AI-suggested automation based on observed patterns",
                        Trigger = new AutomationTriggerDefinition { TypeId = "trigger.window.opened", Parameters = new() { ["processName"] = profile.ProcessName } }
                    })
                });
            }

            if (profile.ProcessName.Contains("explorer", StringComparison.OrdinalIgnoreCase) && profile.UsageStatistics.TotalActivations >= 5)
            {
                recommendations.Add(new RecommendationItem
                {
                    Category = RecommendationCategory.Productivity,
                    Title = "File Explorer used heavily in this workflow",
                    Description = "Consider pinning frequently used folders or creating a quick-access automation.",
                    Confidence = 0.65
                });
            }
        }

        return recommendations.Take(10).ToList();
    }
}
