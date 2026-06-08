using Microsoft.Extensions.Logging;
using WinSpark.Domain.Enums;
using WinSpark.Domain.Interfaces.Automation;
using WinSpark.Domain.Interfaces.Repositories;
using WinSpark.Domain.Models.Automation;

namespace WinSpark.Infrastructure.Automation;

public sealed class AutomationEngine : IAutomationEngine
{
    private readonly IAutomationComponentRegistry _registry;
    private readonly IAutomationSafetyPolicy _safetyPolicy;
    private readonly IAuditTrailRepository _auditTrail;
    private readonly ILogger<AutomationEngine> _logger;

    public event EventHandler<AutomationExecutionSummary>? RuleExecuted;

    public AutomationEngine(
        IAutomationComponentRegistry registry,
        IAutomationSafetyPolicy safetyPolicy,
        IAuditTrailRepository auditTrail,
        ILogger<AutomationEngine> logger)
    {
        _registry = registry;
        _safetyPolicy = safetyPolicy;
        _auditTrail = auditTrail;
        _logger = logger;
    }

    public async Task<AutomationExecutionSummary> ExecuteRuleAsync(AutomationRuleDefinition rule, AutomationContext context, CancellationToken cancellationToken = default)
    {
        var results = new List<AutomationActionResult>();

        foreach (var actionDef in rule.Actions)
        {
            var result = await ExecuteActionAsync(context, actionDef, cancellationToken).ConfigureAwait(false);
            results.Add(result);

            await RecordAuditAsync(rule, context, actionDef, result, cancellationToken).ConfigureAwait(false);
        }

        var summary = new AutomationExecutionSummary
        {
            RuleId = rule.Id,
            RuleName = rule.Name,
            Success = results.All(r => r.Success),
            ActionResults = results,
            ExecutedAtUtc = DateTime.UtcNow
        };

        RuleExecuted?.Invoke(this, summary);
        _logger.LogInformation("Rule '{RuleName}' executed with success={Success}", rule.Name, summary.Success);
        return summary;
    }

    public async Task<AutomationActionResult> ExecuteActionAsync(AutomationContext context, AutomationActionDefinition definition, CancellationToken cancellationToken = default)
    {
        var action = _registry.GetAction(definition.TypeId);
        if (action is null)
            return AutomationActionResult.Failed($"Action '{definition.TypeId}' is not registered.");

        var safety = await _safetyPolicy.EvaluateActionAsync(definition, context, cancellationToken).ConfigureAwait(false);
        if (!safety.IsAllowed)
            return AutomationActionResult.Failed(safety.DenialReason ?? "Action blocked by safety policy.");

        try
        {
            return await action.ExecuteAsync(context, definition, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Action '{ActionType}' failed", definition.TypeId);
            return AutomationActionResult.Failed(ex.Message);
        }
    }

    private async Task RecordAuditAsync(
        AutomationRuleDefinition rule,
        AutomationContext context,
        AutomationActionDefinition actionDef,
        AutomationActionResult result,
        CancellationToken cancellationToken)
    {
        try
        {
            await _auditTrail.InsertAsync(new Domain.Entities.AuditTrailEntity
            {
                RuleId = rule.Id,
                RuleName = rule.Name,
                TriggeredBy = context.Source,
                ActionName = actionDef.TypeId,
                TargetWindowHandle = context.WindowHandle,
                TargetProcessName = context.ProcessName,
                TargetWindowTitle = context.WindowTitle,
                ExecutedAtUtc = DateTime.UtcNow,
                Result = result.Result,
                Success = result.Success,
                Details = result.Message,
                ErrorMessage = result.ErrorMessage
            }, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to record audit trail entry");
        }
    }
}
