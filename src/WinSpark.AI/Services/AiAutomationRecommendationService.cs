using System.Text.Json;
using Microsoft.Extensions.Logging;
using WinSpark.AI.Providers;
using WinSpark.Domain.Constants;
using WinSpark.Domain.Interfaces.AI;
using WinSpark.Domain.Interfaces.Repositories;
using WinSpark.Domain.Models.AI;
using WinSpark.Domain.Models.Automation;

namespace WinSpark.AI.Services;

public sealed class AiAutomationRecommendationService : IAiAutomationRecommendationService
{
    private readonly IDesktopContextEngine _contextEngine;
    private readonly IWorkflowAnalysisService _workflowAnalysis;
    private readonly IAIGateway _gateway;
    private readonly IAISafetyService _safetyService;
    private readonly ISettingsRepository _settingsRepository;
    private readonly ILogger<AiAutomationRecommendationService> _logger;

    public AiAutomationRecommendationService(
        IDesktopContextEngine contextEngine,
        IWorkflowAnalysisService workflowAnalysis,
        IAIGateway gateway,
        IAISafetyService safetyService,
        ISettingsRepository settingsRepository,
        ILogger<AiAutomationRecommendationService> logger)
    {
        _contextEngine = contextEngine;
        _workflowAnalysis = workflowAnalysis;
        _gateway = gateway;
        _safetyService = safetyService;
        _settingsRepository = settingsRepository;
        _logger = logger;
    }

    public async Task<IReadOnlyList<AiAutomationRecommendation>> GenerateRecommendationsAsync(CancellationToken cancellationToken = default)
    {
        if (!_gateway.IsEnabled)
            return [];

        try
        {
            var context = await _contextEngine.BuildCurrentContextAsync(cancellationToken).ConfigureAwait(false);
            var workflows = await _workflowAnalysis.GetStoredInsightsAsync(5, cancellationToken).ConfigureAwait(false);
            var workflowSummary = string.Join("\n", workflows.Select(w => $"- {w.Name}: {w.Description} ({w.Confidence:P0})"));

            var model = await _settingsRepository.GetValueAsync(WinSparkConstants.SettingsAiDefaultModel, cancellationToken).ConfigureAwait(false);
            var prompt =
                "Suggest desktop automation opportunities. Respond with JSON only:\n" +
                "{ \"recommendations\": [{ \"title\": \"...\", \"explanation\": \"...\", \"confidence\": 0.0-1.0, \"reasoning\": \"...\", " +
                "\"draftRule\": { \"name\": \"...\", \"description\": \"...\", \"triggerProcess\": \"...\", \"conditionText\": \"...\", \"actionType\": \"notify|log|activate\" } }] }\n\n" +
                $"Desktop: {context.Summary}\n" +
                $"Open windows: {context.OpenWindowCount}\n" +
                $"Known workflows:\n{workflowSummary}";

            var result = await _gateway.CompleteChatAsync(new ChatCompletionRequest
            {
                SystemPrompt = "You recommend safe, user-approved Windows desktop automations. JSON only. Never suggest sending messages or emails automatically.",
                Messages = [new ChatMessage { Role = "user", Content = _safetyService.FilterSensitiveData(prompt) }],
                MaxTokens = 1500,
                Temperature = 0.3,
                Model = GPT55TurboProvider.NormalizeModelName(string.IsNullOrWhiteSpace(model) ? null : model)
            }, cancellationToken).ConfigureAwait(false);

            if (!result.Success)
            {
                _logger.LogWarning("AI recommendation generation failed: {Error}", result.ErrorMessage);
                return [];
            }

            await _safetyService.LogAuditAsync("ai.recommendations.generated", $"Provider={result.ProviderId}", cancellationToken).ConfigureAwait(false);
            return ParseRecommendations(result.Content);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "AI automation recommendation error");
            return [];
        }
    }

    private static List<AiAutomationRecommendation> ParseRecommendations(string content)
    {
        var list = new List<AiAutomationRecommendation>();
        try
        {
            var start = content.IndexOf('{');
            var end = content.LastIndexOf('}');
            if (start < 0 || end <= start) return list;

            using var doc = JsonDocument.Parse(content[start..(end + 1)]);
            if (!doc.RootElement.TryGetProperty("recommendations", out var arr) || arr.ValueKind != JsonValueKind.Array)
                return list;

            foreach (var item in arr.EnumerateArray())
            {
                DraftAutomationRule? draft = null;
                if (item.TryGetProperty("draftRule", out var dr) && dr.ValueKind == JsonValueKind.Object)
                {
                    var triggerProcess = dr.TryGetProperty("triggerProcess", out var tp) ? tp.GetString() ?? "" : "";
                    var conditionText = dr.TryGetProperty("conditionText", out var ct) ? ct.GetString() ?? "" : "";
                    var actionType = dr.TryGetProperty("actionType", out var at) ? at.GetString() ?? "notify" : "notify";
                    var conditions = new List<AutomationConditionDefinition>();
                    if (!string.IsNullOrWhiteSpace(conditionText))
                    {
                        conditions.Add(new AutomationConditionDefinition
                        {
                            TypeId = AutomationTypeIds.ConditionWindowTitleContains,
                            Parameters = new() { ["text"] = conditionText }
                        });
                    }

                    draft = new DraftAutomationRule
                    {
                        Name = dr.TryGetProperty("name", out var n) ? n.GetString() ?? "AI Rule" : "AI Rule",
                        Description = dr.TryGetProperty("description", out var d) ? d.GetString() ?? "" : "",
                        Trigger = new AutomationTriggerDefinition
                        {
                            TypeId = AutomationTypeIds.TriggerWindowActivated,
                            Parameters = new() { ["processName"] = triggerProcess }
                        },
                        Conditions = conditions,
                        Actions =
                        [
                            new AutomationActionDefinition
                            {
                                TypeId = actionType switch
                                {
                                    "log" => AutomationTypeIds.ActionLogEvent,
                                    "activate" => AutomationTypeIds.ActionActivateWindow,
                                    _ => AutomationTypeIds.ActionShowNotification
                                },
                                Parameters = new() { ["message"] = dr.TryGetProperty("description", out var msg) ? msg.GetString() ?? "AI automation" : "AI automation" }
                            }
                        ]
                    };
                }

                list.Add(new AiAutomationRecommendation
                {
                    Title = item.TryGetProperty("title", out var t) ? t.GetString() ?? "Recommendation" : "Recommendation",
                    Explanation = item.TryGetProperty("explanation", out var e) ? e.GetString() ?? "" : "",
                    Confidence = item.TryGetProperty("confidence", out var c) ? c.GetDouble() : 0.7,
                    AiReasoning = item.TryGetProperty("reasoning", out var r) ? r.GetString() : null,
                    DraftRule = draft
                });
            }
        }
        catch { /* return partial/empty */ }

        return list;
    }
}
