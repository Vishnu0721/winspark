using System.Text.Json;
using Microsoft.Extensions.Logging;
using WinSpark.Domain.Entities;
using WinSpark.Domain.Interfaces.Automation;
using WinSpark.Domain.Interfaces.Repositories;
using WinSpark.Domain.Interfaces.Services;
using WinSpark.Domain.Models.Automation;

namespace WinSpark.Infrastructure.Automation;

public sealed class AutomationExecutionService : IAutomationExecutionService
{
    private readonly IRuleEngine _ruleEngine;
    private readonly IAutomationExecutionRepository _executionRepository;
    private readonly IVerificationService _verificationService;
    private readonly IAutomationTimelineService _timelineService;
    private readonly ILogger<AutomationExecutionService> _logger;

    public AutomationExecutionService(
        IRuleEngine ruleEngine,
        IAutomationExecutionRepository executionRepository,
        IVerificationService verificationService,
        IAutomationTimelineService timelineService,
        ILogger<AutomationExecutionService> logger)
    {
        _ruleEngine = ruleEngine;
        _executionRepository = executionRepository;
        _verificationService = verificationService;
        _timelineService = timelineService;
        _logger = logger;
    }

    public async Task<AutomationExecutionEntity> ExecuteApprovedRuleAsync(
        long ruleId,
        string ruleName,
        string source,
        AutomationContext context,
        CancellationToken cancellationToken = default)
    {
        var execution = new AutomationExecutionEntity
        {
            RuleId = ruleId,
            RuleName = ruleName,
            Source = source,
            Status = AutomationExecutionStatus.Running,
            StartedAtUtc = DateTime.UtcNow
        };

        await _executionRepository.InsertAsync(execution, cancellationToken).ConfigureAwait(false);

        await _timelineService.RecordAsync(
            AutomationTimelineStage.Executed,
            $"Executing rule '{ruleName}'",
            execution.ExecutionId,
            ruleId,
            cancellationToken: cancellationToken).ConfigureAwait(false);

        AutomationExecutionSummary? summary = null;
        try
        {
            summary = await _ruleEngine.ExecuteRuleByIdAsync(ruleId, context, cancellationToken).ConfigureAwait(false);
            var actionJson = summary is null
                ? "[]"
                : JsonSerializer.Serialize(summary.ActionResults);

            execution.Status = summary?.Success == true ? AutomationExecutionStatus.Completed : AutomationExecutionStatus.Failed;
            execution.CompletedAtUtc = DateTime.UtcNow;
            execution.ActionResultsJson = actionJson;
            execution.Error = summary?.Success == true ? null : BuildErrorMessage(summary);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Rule execution failed for rule {RuleId}", ruleId);
            execution.Status = AutomationExecutionStatus.Failed;
            execution.CompletedAtUtc = DateTime.UtcNow;
            execution.Error = ex.Message;
        }

        await _executionRepository.UpdateAsync(execution, cancellationToken).ConfigureAwait(false);

        var verification = await _verificationService.VerifyExecutionAsync(execution, summary, cancellationToken).ConfigureAwait(false);
        execution.VerificationStatus = verification.Status;
        execution.VerificationResult = verification.Message;
        execution.VerificationLevel = verification.Level;
        execution.VerificationConfidence = verification.Confidence;
        await _executionRepository.UpdateAsync(execution, cancellationToken).ConfigureAwait(false);

        await _timelineService.RecordAsync(
            AutomationTimelineStage.Verified,
            verification.IsVerified
                ? $"Verification passed for '{ruleName}'"
                : $"Verification status: {verification.Status} — {verification.Message}",
            execution.ExecutionId,
            ruleId,
            cancellationToken: cancellationToken).ConfigureAwait(false);

        return execution;
    }

    public Task<IReadOnlyList<AutomationExecutionEntity>> GetRecentExecutionsAsync(int limit = 50, CancellationToken cancellationToken = default)
        => _executionRepository.GetRecentAsync(limit, cancellationToken);

    private static string? BuildErrorMessage(AutomationExecutionSummary? summary)
    {
        if (summary is null)
            return "Execution returned no summary.";

        var failures = summary.ActionResults.Where(r => !r.Success).Select(r => r.ErrorMessage ?? r.Message).ToList();
        return failures.Count == 0 ? "Rule execution failed." : string.Join("; ", failures);
    }
}
