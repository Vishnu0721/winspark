using System.Text.Json;
using System.Text.RegularExpressions;
using WinSpark.Domain.Constants;
using WinSpark.Domain.Interfaces.AI;
using WinSpark.Domain.Interfaces.Repositories;
using WinSpark.Domain.Models.AI;
using WinSpark.Domain.Models.Automation;

namespace WinSpark.AI.Intent;

public sealed class IntentProcessor : IIntentProcessor
{
    private readonly IAIGateway _gateway;
    private readonly IAISafetyService _safetyService;
    private readonly IIntentHistoryRepository _intentHistoryRepository;
    private readonly IDesktopContextEngine _contextEngine;

    public IntentProcessor(
        IAIGateway gateway,
        IAISafetyService safetyService,
        IIntentHistoryRepository intentHistoryRepository,
        IDesktopContextEngine contextEngine)
    {
        _gateway = gateway;
        _safetyService = safetyService;
        _intentHistoryRepository = intentHistoryRepository;
        _contextEngine = contextEngine;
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
        DraftAutomationRule? draft = null;
        string interpreted;

        if (_gateway.IsEnabled)
        {
            var context = await _contextEngine.BuildCurrentContextAsync(cancellationToken).ConfigureAwait(false);
            var aiResult = await _gateway.CompleteChatAsync(new ChatCompletionRequest
            {
                SystemPrompt = """
                    You are an automation rule assistant. Convert natural language into automation rules.
                    Respond with JSON only: { "name": "...", "description": "...", "triggerProcess": "...", "actionProcess": "...", "actionType": "open|activate|notify" }
                    """,
                Messages = [new ChatMessage { Role = "user", Content = $"Desktop context: {context.Summary}\nUser request: {filteredInput}" }],
                MaxTokens = 512,
                Temperature = 0.2
            }, cancellationToken).ConfigureAwait(false);

            if (aiResult.Success)
            {
                draft = TryParseAiDraft(aiResult.Content, filteredInput);
                interpreted = draft?.Description ?? aiResult.Content;
            }
            else
            {
                draft = ParseHeuristic(filteredInput);
                interpreted = draft?.Description ?? "Heuristic interpretation";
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

        await _safetyService.LogAuditAsync("intent.processed", $"HistoryId={historyId}; Input length={userInput.Length}", cancellationToken).ConfigureAwait(false);

        return new IntentProcessingResult
        {
            Success = draft is not null,
            OriginalInput = userInput,
            InterpretedIntent = interpreted,
            DraftRule = draft,
            RequiresUserApproval = true,
            ErrorMessage = draft is null ? "Could not parse automation intent." : null
        };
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
