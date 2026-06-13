using WinSpark.Domain.Entities;
using WinSpark.Domain.Interfaces.Repositories;
using WinSpark.Domain.Interfaces.Services;

namespace WinSpark.Infrastructure.Services;

public sealed class AutomationTimelineService : IAutomationTimelineService
{
    private readonly IAutomationTimelineRepository _repository;

    public AutomationTimelineService(IAutomationTimelineRepository repository) => _repository = repository;

    public async Task RecordAsync(
        string stage,
        string summary,
        string? executionId = null,
        long? ruleId = null,
        string? detailsJson = null,
        CancellationToken cancellationToken = default)
    {
        await _repository.InsertAsync(new AutomationTimelineEntity
        {
            Stage = stage,
            Summary = summary,
            ExecutionId = executionId,
            RuleId = ruleId,
            DetailsJson = detailsJson,
            OccurredAtUtc = DateTime.UtcNow
        }, cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<AutomationTimelineEntry>> GetRecentAsync(int limit = 100, CancellationToken cancellationToken = default)
    {
        var entries = await _repository.GetRecentAsync(limit, cancellationToken).ConfigureAwait(false);
        return entries.Select(e => new AutomationTimelineEntry
        {
            EventId = e.EventId,
            ExecutionId = e.ExecutionId,
            RuleId = e.RuleId,
            Stage = e.Stage,
            Summary = e.Summary,
            DetailsJson = e.DetailsJson,
            OccurredAtUtc = e.OccurredAtUtc
        }).ToList();
    }
}
