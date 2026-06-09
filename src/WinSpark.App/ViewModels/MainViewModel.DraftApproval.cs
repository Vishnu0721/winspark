using System.Text.Json;
using WinSpark.Domain.Interfaces.AI;
using WinSpark.Domain.Models.AI;
using WinSpark.Domain.Models.Automation;
using WinSpark.Infrastructure.Automation;

namespace WinSpark.App.ViewModels;

public partial class MainViewModel
{
    private DraftAutomationRule? _pendingIntentDraftRule;

    private async Task<ApprovalExecutionResult> ApproveAndExecuteDraftAsync(
        DraftAutomationRule draft,
        string auditEventType,
        string sourceLabel,
        IAISafetyService safetyService,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(draft.Name) || draft.Actions.Count == 0)
        {
            return ApprovalExecutionResult.Failed("Draft automation is missing a name or actions.");
        }

        var rule = DraftAutomationRuleConverter.ToRuleDefinition(draft, enabled: true);
        var ruleId = await _ruleEngine.SaveRuleAsync(rule, cancellationToken).ConfigureAwait(false);

        await safetyService.LogAuditAsync(auditEventType, $"User approved draft '{draft.Name}' — rule {ruleId} created and enabled", cancellationToken)
            .ConfigureAwait(false);

        var executionContext = new AutomationContext
        {
            Source = $"Approval:{sourceLabel}"
        };

        var summary = await _ruleEngine.ExecuteRuleByIdAsync(ruleId, executionContext, cancellationToken).ConfigureAwait(false);
        var executed = summary is not null;
        var success = summary?.Success == true;

        await safetyService.LogAuditAsync("automation.verified",
            $"Rule {ruleId} ('{draft.Name}') execution verified: success={success}, actions={summary?.ActionResults.Count ?? 0}",
            cancellationToken).ConfigureAwait(false);

        await RefreshRulesAsync().ConfigureAwait(false);
        await RefreshAuditTrailAsync().ConfigureAwait(false);

        return new ApprovalExecutionResult
        {
            Success = success,
            RuleId = ruleId,
            RuleName = draft.Name,
            Executed = executed,
            ExecutionMessage = summary is null
                ? "Rule saved but execution returned no summary."
                : success
                    ? $"Rule executed successfully ({summary.ActionResults.Count} action(s))."
                    : $"Rule executed with failures: {string.Join("; ", summary.ActionResults.Where(r => !r.Success).Select(r => r.ErrorMessage ?? r.Message))}"
        };
    }

    private static DraftAutomationRule? TryParseDraftFromPreview(string preview)
    {
        if (string.IsNullOrWhiteSpace(preview))
            return null;

        try
        {
            return JsonSerializer.Deserialize<DraftAutomationRule>(preview, new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true
            });
        }
        catch
        {
            return null;
        }
    }
}

public sealed class ApprovalExecutionResult
{
    public bool Success { get; init; }
    public long RuleId { get; init; }
    public string RuleName { get; init; } = string.Empty;
    public bool Executed { get; init; }
    public string ExecutionMessage { get; init; } = string.Empty;

    public static ApprovalExecutionResult Failed(string message) => new()
    {
        Success = false,
        ExecutionMessage = message
    };
}
