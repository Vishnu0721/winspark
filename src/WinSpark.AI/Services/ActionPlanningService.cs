using System.Text.Json;
using Microsoft.Extensions.Logging;
using WinSpark.AI.Providers;
using WinSpark.Domain.Constants;
using WinSpark.Domain.Interfaces.AI;
using WinSpark.Domain.Interfaces.Repositories;
using WinSpark.Domain.Models.AI;

namespace WinSpark.AI.Services;

public sealed class ActionPlanningService : IActionPlanningService
{
    private readonly IAIGateway _gateway;
    private readonly IAISafetyService _safetyService;
    private readonly IAutomationFeedbackService _feedbackService;
    private readonly ISettingsRepository _settingsRepository;
    private readonly ILogger<ActionPlanningService> _logger;

    public ActionPlanningService(
        IAIGateway gateway,
        IAISafetyService safetyService,
        IAutomationFeedbackService feedbackService,
        ISettingsRepository settingsRepository,
        ILogger<ActionPlanningService> logger)
    {
        _gateway = gateway;
        _safetyService = safetyService;
        _feedbackService = feedbackService;
        _settingsRepository = settingsRepository;
        _logger = logger;
    }

    public async Task<ActionPlan?> CreatePlanAsync(string userIntent, CancellationToken cancellationToken = default)
    {
        if (!_gateway.IsEnabled || string.IsNullOrWhiteSpace(userIntent))
            return null;

        try
        {
            var feedbackContext = await _feedbackService.BuildFeedbackContextAsync(cancellationToken).ConfigureAwait(false);
            var model = await _settingsRepository.GetValueAsync(WinSparkConstants.SettingsAiDefaultModel, cancellationToken).ConfigureAwait(false);

            var prompt =
                "Create a structured automation plan. Respond with JSON only:\n" +
                "{ \"trigger\": \"...\", \"conditions\": [\"...\"], \"actions\": [{ \"actionType\": \"...\", \"description\": \"...\", \"connectorId\": \"\", \"parameters\": {} }], " +
                "\"verificationSteps\": [{ \"description\": \"...\", \"connectorId\": \"\", \"verificationType\": \"...\", \"parameters\": {} }], " +
                "\"reasoning\": \"...\", \"confidence\": 0.0-1.0 }\n\n" +
                $"User intent: {userIntent}\n\n" +
                $"Learning context:\n{feedbackContext}";

            var result = await _gateway.CompleteChatAsync(new ChatCompletionRequest
            {
                SystemPrompt = "You plan safe desktop automations with explicit verification steps. JSON only. Never auto-send messages without user approval step.",
                Messages = [new ChatMessage { Role = "user", Content = _safetyService.FilterSensitiveData(prompt) }],
                Model = string.IsNullOrWhiteSpace(model) ? GPT55TurboProvider.DefaultModelName : model,
                MaxTokens = 2048,
                Temperature = 0.2
            }, cancellationToken).ConfigureAwait(false);

            if (string.IsNullOrWhiteSpace(result.Content))
                return null;

            return ParsePlan(userIntent, result.Content);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Action planning failed for intent: {Intent}", userIntent);
            return null;
        }
    }

    private static ActionPlan? ParsePlan(string intent, string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        var actions = new List<ActionPlanStep>();
        if (root.TryGetProperty("actions", out var actionsEl) && actionsEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var action in actionsEl.EnumerateArray())
            {
                var parameters = new Dictionary<string, string>();
                if (action.TryGetProperty("parameters", out var paramsEl) && paramsEl.ValueKind == JsonValueKind.Object)
                {
                    foreach (var prop in paramsEl.EnumerateObject())
                        parameters[prop.Name] = prop.Value.ToString();
                }

                actions.Add(new ActionPlanStep
                {
                    ActionType = action.TryGetProperty("actionType", out var at) ? at.GetString() ?? "" : "",
                    Description = action.TryGetProperty("description", out var desc) ? desc.GetString() ?? "" : "",
                    ConnectorId = action.TryGetProperty("connectorId", out var cid) ? cid.GetString() ?? "" : "",
                    Parameters = parameters
                });
            }
        }

        var verificationSteps = new List<ActionPlanVerificationStep>();
        if (root.TryGetProperty("verificationSteps", out var verifyEl) && verifyEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var step in verifyEl.EnumerateArray())
            {
                var parameters = new Dictionary<string, string>();
                if (step.TryGetProperty("parameters", out var paramsEl) && paramsEl.ValueKind == JsonValueKind.Object)
                {
                    foreach (var prop in paramsEl.EnumerateObject())
                        parameters[prop.Name] = prop.Value.ToString();
                }

                verificationSteps.Add(new ActionPlanVerificationStep
                {
                    Description = step.TryGetProperty("description", out var desc) ? desc.GetString() ?? "" : "",
                    ConnectorId = step.TryGetProperty("connectorId", out var cid) ? cid.GetString() ?? "" : "",
                    VerificationType = step.TryGetProperty("verificationType", out var vt) ? vt.GetString() ?? "" : "",
                    Parameters = parameters
                });
            }
        }

        var conditions = new List<string>();
        if (root.TryGetProperty("conditions", out var condEl) && condEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var condition in condEl.EnumerateArray())
                conditions.Add(condition.GetString() ?? "");
        }

        return new ActionPlan
        {
            Intent = intent,
            Trigger = root.TryGetProperty("trigger", out var trigger) ? trigger.GetString() ?? "" : "",
            Conditions = conditions,
            Actions = actions,
            VerificationSteps = verificationSteps,
            Reasoning = root.TryGetProperty("reasoning", out var reasoning) ? reasoning.GetString() ?? "" : "",
            Confidence = root.TryGetProperty("confidence", out var conf) && conf.TryGetDouble(out var confidence) ? confidence : 0.5
        };
    }
}
