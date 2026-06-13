using System.Text.Json;
using WinSpark.Domain.Entities;
using WinSpark.Domain.Interfaces.AI;
using WinSpark.Domain.Interfaces.Automation;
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

        await _timelineService.RecordAsync(
            AutomationTimelineStage.Approved,
            $"User approved draft '{draft.Name}'",
            ruleId: ruleId,
            cancellationToken: cancellationToken).ConfigureAwait(false);

        await safetyService.LogAuditAsync(auditEventType, $"User approved draft '{draft.Name}' — rule {ruleId} created and enabled", cancellationToken)
            .ConfigureAwait(false);

        await _feedbackService.RecordRuleAcceptedAsync(ruleId, draft.Name, cancellationToken).ConfigureAwait(false);

        var executionContext = new AutomationContext
        {
            Source = $"Approval:{sourceLabel}"
        };

        var execution = await _automationExecutionService.ExecuteApprovedRuleAsync(
            ruleId,
            draft.Name,
            $"Approval:{sourceLabel}",
            executionContext,
            cancellationToken).ConfigureAwait(false);

        await _feedbackService.RecordAutomationOutcomeAsync(
            execution.ExecutionId,
            execution.Status == AutomationExecutionStatus.Completed,
            execution.VerificationResult ?? execution.Error ?? execution.Status,
            cancellationToken).ConfigureAwait(false);

        await safetyService.LogAuditAsync("automation.verified",
            $"Rule {ruleId} ('{draft.Name}') execution verified: status={execution.VerificationStatus}, execution={execution.Status}",
            cancellationToken).ConfigureAwait(false);

        await RefreshRulesAsync().ConfigureAwait(false);
        await RefreshAuditTrailAsync().ConfigureAwait(false);
        await RefreshAutomationExecutionsAsync().ConfigureAwait(false);
        await RefreshAutomationTimelineAsync().ConfigureAwait(false);

        var success = execution.Status == AutomationExecutionStatus.Completed;
        return new ApprovalExecutionResult
        {
            Success = success,
            RuleId = ruleId,
            RuleName = draft.Name,
            ExecutionId = execution.ExecutionId,
            Executed = true,
            VerificationStatus = execution.VerificationStatus,
            ExecutionMessage = success
                ? $"Rule executed and {execution.VerificationStatus.ToLowerInvariant()}: {execution.VerificationResult}"
                : $"Rule execution {execution.Status}: {execution.Error ?? execution.VerificationResult}"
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
    public string ExecutionId { get; init; } = string.Empty;
    public bool Executed { get; init; }
    public string VerificationStatus { get; init; } = AutomationVerificationStatus.Unknown;
    public string ExecutionMessage { get; init; } = string.Empty;

    public static ApprovalExecutionResult Failed(string message) => new()
    {
        Success = false,
        ExecutionMessage = message
    };
}
