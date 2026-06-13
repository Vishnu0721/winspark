using System.Text.Json;
using System.Text.RegularExpressions;
using WinSpark.AI.Providers;
using WinSpark.Domain.Constants;
using WinSpark.Domain.Entities;
using WinSpark.Domain.Interfaces.AI;
using WinSpark.Domain.Interfaces.Repositories;
using WinSpark.Domain.Interfaces.Services;
using WinSpark.Domain.Models.AI;
using WinSpark.Domain.Models.Automation;

namespace WinSpark.AI.Intent;

public sealed class IntentProcessor : IIntentProcessor
{
    private readonly IAIGateway _gateway;
    private readonly IAISafetyService _safetyService;
    private readonly IIntentHistoryRepository _intentHistoryRepository;
    private readonly IDesktopContextEngine _contextEngine;
    private readonly ISettingsRepository _settingsRepository;
    private readonly IAutomationTimelineService? _timelineService;

    public IntentProcessor(
        IAIGateway gateway,
        IAISafetyService safetyService,
        IIntentHistoryRepository intentHistoryRepository,
        IDesktopContextEngine contextEngine,
        ISettingsRepository settingsRepository,
        IAutomationTimelineService? timelineService = null)
    {
        _gateway = gateway;
        _safetyService = safetyService;
        _intentHistoryRepository = intentHistoryRepository;
        _contextEngine = contextEngine;
        _settingsRepository = settingsRepository;
        _timelineService = timelineService;
    }

    public string ProcessorId => "winspark-intent-processor";

    public async Task<IntentProcessingResult> ProcessIntentAsync(string userInput, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(userInput))
        {
            return new IntentProcessingResult
            {
                Success = false,
                OriginalInput = userInput,
                ErrorMessage = "Input is empty."
            };
        }

        var validation = await _safetyService.ValidatePromptAsync(userInput, cancellationToken).ConfigureAwait(false);
        if (!validation.IsValid)
        {
            return new IntentProcessingResult
            {
                Success = false,
                OriginalInput = userInput,
                ErrorMessage = validation.Reason
            };
        }

        var filteredInput = _safetyService.FilterSensitiveData(userInput);

        if (_timelineService is not null)
        {
            await _timelineService.RecordAsync(AutomationTimelineStage.Detected, $"Intent detected: {filteredInput}", cancellationToken: cancellationToken)
                .ConfigureAwait(false);
        }

        DraftAutomationRule? draft = null;
        string interpreted;
        string? aiReasoning = null;

        if (_gateway.IsEnabled)
        {
            var context = await _contextEngine.BuildCurrentContextAsync(cancellationToken).ConfigureAwait(false);
            var model = await _settingsRepository.GetValueAsync(WinSparkConstants.SettingsAiDefaultModel, cancellationToken).ConfigureAwait(false);
            var maxTokensStr = await _settingsRepository.GetValueAsync(WinSparkConstants.SettingsAiMaxTokens, cancellationToken).ConfigureAwait(false);
            var tempStr = await _settingsRepository.GetValueAsync(WinSparkConstants.SettingsAiTemperature, cancellationToken).ConfigureAwait(false);

            var aiResult = await _gateway.CompleteChatAsync(new ChatCompletionRequest
            {
                SystemPrompt = """
                    You are a WinSpark automation rule generator. Convert natural language into executable draft rules.
                    Never suggest sending messages or emails automatically. User approval is always required.
                    Respond with JSON only:
                    {
                      "name": "...",
                      "description": "...",
                      "reasoning": "...",
                      "trigger": { "type": "MessageReceived|WindowOpened|WindowActivated|NotificationReceived", "processName": "...", "conditionText": "..." },
                      "action": { "type": "Notification|Log|ActivateWindow", "message": "..." }
                    }
                    """,
                Messages = [new ChatMessage { Role = "user", Content = $"Desktop context: {context.Summary}\nUser request: {filteredInput}" }],
                MaxTokens = int.TryParse(maxTokensStr, out var mt) ? Math.Min(mt, 2048) : 1024,
                Temperature = double.TryParse(tempStr, out var t) ? t : 0.2,
                Model = GPT55TurboProvider.NormalizeModelName(string.IsNullOrWhiteSpace(model) ? null : model)
            }, cancellationToken).ConfigureAwait(false);

            if (aiResult.Success)
            {
                draft = TryParseAiDraftV2(aiResult.Content, filteredInput) ?? TryParseAiDraft(aiResult.Content, filteredInput);
                aiReasoning = ExtractReasoning(aiResult.Content);
                interpreted = draft?.Description ?? aiResult.Content;
            }
            else
            {
                draft = ParseHeuristic(filteredInput);
                interpreted = draft?.Description ?? "Heuristic interpretation (AI unavailable)";
            }
        }
        else
        {
            draft = ParseHeuristic(filteredInput);
            interpreted = draft?.Description ?? "Heuristic interpretation (AI disabled)";
        }

        var historyId = await _intentHistoryRepository.InsertAsync(new Domain.Entities.IntentHistoryEntity
        {
            OriginalInput = userInput,
            InterpretedIntent = interpreted,
            DraftRuleJson = draft is not null ? JsonSerializer.Serialize(draft) : null,
            ProcessedAtUtc = DateTime.UtcNow
        }, cancellationToken).ConfigureAwait(false);

        await _safetyService.LogAuditAsync("intent.processed", $"HistoryId={historyId}; AI={_gateway.IsEnabled}; Input length={userInput.Length}", cancellationToken).ConfigureAwait(false);

        if (_timelineService is not null)
        {
            await _timelineService.RecordAsync(
                draft is not null ? AutomationTimelineStage.RuleGenerated : AutomationTimelineStage.Understood,
                draft is not null ? $"Rule draft generated: {draft.Name}" : $"Intent understood: {interpreted}",
                detailsJson: draft is not null ? JsonSerializer.Serialize(draft) : null,
                cancellationToken: cancellationToken).ConfigureAwait(false);
        }

        return new IntentProcessingResult
        {
            Success = draft is not null,
            OriginalInput = userInput,
            InterpretedIntent = interpreted,
            DraftRule = draft,
            AiReasoning = aiReasoning,
            RequiresUserApproval = true,
            ErrorMessage = draft is null ? "Could not parse automation intent." : null
        };
    }

    private static string? ExtractReasoning(string content)
    {
        try
        {
            var start = content.IndexOf('{');
            var end = content.LastIndexOf('}');
            if (start < 0 || end <= start) return null;
            using var doc = JsonDocument.Parse(content[start..(end + 1)]);
            return doc.RootElement.TryGetProperty("reasoning", out var r) ? r.GetString() : null;
        }
        catch { return null; }
    }

    private static DraftAutomationRule? TryParseAiDraftV2(string content, string originalInput)
    {
        try
        {
            var start = content.IndexOf('{');
            var end = content.LastIndexOf('}');
            if (start < 0 || end <= start) return null;

            using var doc = JsonDocument.Parse(content[start..(end + 1)]);
            var root = doc.RootElement;
            if (!root.TryGetProperty("trigger", out var trigger) || !root.TryGetProperty("action", out var action))
                return null;

            var triggerType = trigger.TryGetProperty("type", out var tt) ? tt.GetString() ?? "WindowActivated" : "WindowActivated";
            var processName = trigger.TryGetProperty("processName", out var pn) ? pn.GetString() ?? "" : "";
            var conditionText = trigger.TryGetProperty("conditionText", out var ct) ? ct.GetString() ?? "" : "";
            var actionType = action.TryGetProperty("type", out var at) ? at.GetString() ?? "Notification" : "Notification";
            var message = action.TryGetProperty("message", out var msg) ? msg.GetString() ?? originalInput : originalInput;

            var triggerTypeId = triggerType switch
            {
                "MessageReceived" or "NotificationReceived" => AutomationTypeIds.TriggerNotificationReceived,
                "WindowOpened" => AutomationTypeIds.TriggerWindowOpened,
                _ => AutomationTypeIds.TriggerWindowActivated
            };

            var conditions = new List<AutomationConditionDefinition>();
            if (!string.IsNullOrWhiteSpace(conditionText))
            {
                conditions.Add(new AutomationConditionDefinition
                {
                    TypeId = AutomationTypeIds.ConditionWindowTitleContains,
                    Parameters = new() { ["text"] = conditionText }
                });
            }

            return new DraftAutomationRule
            {
                Name = root.TryGetProperty("name", out var n) ? n.GetString() ?? "AI Draft Rule" : "AI Draft Rule",
                Description = root.TryGetProperty("description", out var d) ? d.GetString() ?? originalInput : originalInput,
                Trigger = new AutomationTriggerDefinition
                {
                    TypeId = triggerTypeId,
                    Parameters = new Dictionary<string, string> { ["processName"] = processName }
                },
                Conditions = conditions,
                Actions =
                [
                    new AutomationActionDefinition
                    {
                        TypeId = actionType switch
                        {
                            "Log" => AutomationTypeIds.ActionLogEvent,
                            "ActivateWindow" => AutomationTypeIds.ActionActivateWindow,
                            _ => AutomationTypeIds.ActionShowNotification
                        },
                        Parameters = new Dictionary<string, string> { ["message"] = message, ["processName"] = processName }
                    }
                ]
            };
        }
        catch
        {
            return null;
        }
    }

    private static DraftAutomationRule? TryParseAiDraft(string content, string originalInput)
    {
        try
        {
            var jsonStart = content.IndexOf('{');
            var jsonEnd = content.LastIndexOf('}');
            if (jsonStart < 0 || jsonEnd <= jsonStart)
                return ParseHeuristic(originalInput);

            using var doc = JsonDocument.Parse(content[jsonStart..(jsonEnd + 1)]);
            var root = doc.RootElement;
            var triggerProcess = root.TryGetProperty("triggerProcess", out var tp) ? tp.GetString() ?? "" : "";
            var actionProcess = root.TryGetProperty("actionProcess", out var ap) ? ap.GetString() ?? "" : "";
            var actionType = root.TryGetProperty("actionType", out var at) ? at.GetString() ?? "open" : "open";

            return new DraftAutomationRule
            {
                Name = root.TryGetProperty("name", out var n) ? n.GetString() ?? "AI Draft Rule" : "AI Draft Rule",
                Description = root.TryGetProperty("description", out var d) ? d.GetString() ?? originalInput : originalInput,
                Trigger = new AutomationTriggerDefinition
                {
                    TypeId = "trigger.window.opened",
                    Parameters = new Dictionary<string, string> { ["processName"] = triggerProcess }
                },
                Actions =
                [
                    new AutomationActionDefinition
                    {
                        TypeId = actionType switch
                        {
                            "notify" => "action.show_notification",
                            "activate" => "action.activate_window",
                            _ => "action.bring_to_front"
                        },
                        Parameters = new Dictionary<string, string> { ["processName"] = actionProcess, ["message"] = originalInput }
                    }
                ]
            };
        }
        catch
        {
            return ParseHeuristic(originalInput);
        }
    }

    private static DraftAutomationRule? ParseHeuristic(string input)
    {
        var whenMatch = Regex.Match(input, @"when\s+(?:i\s+)?open\s+(\w+)", RegexOptions.IgnoreCase);
        var whenOpensMatch = Regex.Match(input, @"when\s+(\w+)\s+opens", RegexOptions.IgnoreCase);
        var thenMatch = Regex.Match(input, @"(?:then\s+)?open\s+(\w[\w\s]*)", RegexOptions.IgnoreCase);
        var folderMatch = Regex.Match(input, @"(?:load|open)\s+(?:my\s+)?(.+?\s+folder)", RegexOptions.IgnoreCase);
        var notifyMatch = Regex.Match(input, @"(?:show\s+(?:a\s+)?)?notif(?:ication)?", RegexOptions.IgnoreCase);

        var triggerApp = whenMatch.Success
            ? whenMatch.Groups[1].Value.Trim()
            : whenOpensMatch.Success
                ? whenOpensMatch.Groups[1].Value.Trim()
                : null;

        if (triggerApp is null)
            return null;

        var actions = new List<AutomationActionDefinition>();

        if (notifyMatch.Success)
        {
            actions.Add(new AutomationActionDefinition
            {
                TypeId = AutomationTypeIds.ActionShowNotification,
                Parameters = new Dictionary<string, string>
                {
                    ["message"] = $"Automation triggered: {input}",
                    ["processName"] = triggerApp
                }
            });
        }

        if (thenMatch.Success)
        {
            actions.Add(new AutomationActionDefinition
            {
                TypeId = AutomationTypeIds.ActionBringToFront,
                Parameters = new Dictionary<string, string> { ["processName"] = thenMatch.Groups[1].Value.Trim() }
            });
        }

        if (folderMatch.Success)
        {
            actions.Add(new AutomationActionDefinition
            {
                TypeId = AutomationTypeIds.ActionShowNotification,
                Parameters = new Dictionary<string, string>
                {
                    ["message"] = $"Open folder: {folderMatch.Groups[1].Value.Trim()}"
                }
            });
        }

        if (actions.Count == 0)
        {
            actions.Add(new AutomationActionDefinition
            {
                TypeId = AutomationTypeIds.ActionLogEvent,
                Parameters = new Dictionary<string, string> { ["message"] = input }
            });
        }

        return new DraftAutomationRule
        {
            Name = $"When {triggerApp} opens",
            Description = input,
            Trigger = new AutomationTriggerDefinition
            {
                TypeId = AutomationTypeIds.TriggerWindowOpened,
                Parameters = new Dictionary<string, string> { ["processName"] = triggerApp }
            },
            Actions = actions
        };
    }
}
