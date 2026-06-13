using WinSpark.Domain.Interfaces.Repositories;
using WinSpark.Domain.Interfaces.Services;

namespace WinSpark.Infrastructure.Services;

public sealed class AutomationReplayService : IAutomationReplayService
{
    private readonly IAutomationExecutionRepository _executionRepository;
    private readonly IAutomationTimelineRepository _timelineRepository;

    public AutomationReplayService(
        IAutomationExecutionRepository executionRepository,
        IAutomationTimelineRepository timelineRepository)
    {
        _executionRepository = executionRepository;
        _timelineRepository = timelineRepository;
    }

    public async Task<AutomationReplayDetail?> GetReplayAsync(string executionId, CancellationToken cancellationToken = default)
    {
        var execution = await _executionRepository.GetByExecutionIdAsync(executionId, cancellationToken).ConfigureAwait(false);
        if (execution is null)
            return null;

        var timeline = await _timelineRepository.GetRecentAsync(200, cancellationToken).ConfigureAwait(false);
        var related = timeline
            .Where(t => string.Equals(t.ExecutionId, executionId, StringComparison.OrdinalIgnoreCase))
            .OrderBy(t => t.OccurredAtUtc)
            .Select(t => new AutomationReplayTimelineEntry
            {
                Stage = t.Stage,
                Summary = t.Summary,
                OccurredAtUtc = t.OccurredAtUtc,
                DetailsJson = t.DetailsJson
            })
            .ToList();

        return new AutomationReplayDetail
        {
            ExecutionId = execution.ExecutionId,
            RuleName = execution.RuleName,
            Status = execution.Status,
            VerificationStatus = execution.VerificationStatus,
            VerificationLevel = execution.VerificationLevel,
            VerificationConfidence = execution.VerificationConfidence,
            VerificationResult = execution.VerificationResult,
            ActionResultsJson = execution.ActionResultsJson,
            Timeline = related,
            ReplaySummary = BuildSummary(execution, related)
        };
    }

    private static string BuildSummary(Domain.Entities.AutomationExecutionEntity execution, IReadOnlyList<AutomationReplayTimelineEntry> timeline)
    {
        var stages = timeline.Count == 0
            ? "No timeline events"
            : string.Join(" → ", timeline.Select(t => t.Stage));
        return $"Rule '{execution.RuleName}' {execution.Status}. Verification: {execution.VerificationStatus} (L{execution.VerificationLevel}, {execution.VerificationConfidence:P0}). Timeline: {stages}";
    }
}
