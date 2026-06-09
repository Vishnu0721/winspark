using System.Text.Json;
using WinSpark.Domain.Interfaces.Agents;
using WinSpark.Domain.Interfaces.Repositories;
using WinSpark.Domain.Models.Agents;

namespace WinSpark.AI.Agents.Application;

public sealed class WorkflowDetectionEngine : IWorkflowDetectionEngine
{
    private const int MinSequenceLength = 2;
    private const int MinOccurrences = 2;

    private readonly IWorkflowPatternRepository _patternRepository;
    private readonly IDetectedWorkflowRepository _workflowRepository;
    private readonly object _lock = new();

    public WorkflowDetectionEngine(
        IWorkflowPatternRepository patternRepository,
        IDetectedWorkflowRepository workflowRepository)
    {
        _patternRepository = patternRepository;
        _workflowRepository = workflowRepository;
    }

    public async Task RecordStepAsync(string processName, string? windowTitle = null, CancellationToken cancellationToken = default)
    {
        lock (_lock)
        {
            // serialize step recording
        }

        await _patternRepository.InsertAsync(new Domain.Entities.WorkflowPatternEntity
        {
            PatternKey = $"{processName}:{windowTitle ?? "*"}",
            ProcessName = processName,
            WindowTitle = windowTitle,
            SequenceIndex = 0,
            OccurredAtUtc = DateTime.UtcNow
        }, cancellationToken).ConfigureAwait(false);

        var cutoff = DateTime.UtcNow.AddDays(-7);
        await _patternRepository.PruneOlderThanAsync(cutoff, cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<DetectedWorkflow>> DetectWorkflowsAsync(CancellationToken cancellationToken = default)
    {
        var patterns = await _patternRepository.GetRecentAsync(200, cancellationToken).ConfigureAwait(false);
        var sequences = patterns
            .OrderBy(p => p.OccurredAtUtc)
            .Select(p => p.ProcessName)
            .ToList();

        var detected = new List<DetectedWorkflow>();
        for (var len = MinSequenceLength; len <= 5; len++)
        {
            var windows = sequences
                .Select((s, i) => sequences.Skip(i).Take(len).ToList())
                .Where(w => w.Count == len)
                .GroupBy(w => string.Join("→", w))
                .Where(g => g.Count() >= MinOccurrences);

            foreach (var group in windows)
            {
                var steps = group.Key.Split('→');
                var workflow = new DetectedWorkflow
                {
                    Name = $"Workflow: {string.Join(" → ", steps)}",
                    Steps = steps,
                    OccurrenceCount = group.Count(),
                    Confidence = Math.Min(0.95, 0.4 + group.Count() * 0.1),
                    SuggestedAutomationJson = JsonSerializer.Serialize(new { steps, draftOnly = true, requiresApproval = true })
                };
                detected.Add(workflow);

                await _workflowRepository.UpsertAsync(new Domain.Entities.DetectedWorkflowEntity
                {
                    WorkflowId = $"wf-{string.Join("-", steps)}".GetHashCode().ToString("X"),
                    Name = workflow.Name,
                    StepsJson = JsonSerializer.Serialize(steps),
                    OccurrenceCount = workflow.OccurrenceCount,
                    Confidence = workflow.Confidence,
                    SuggestedAutomationJson = workflow.SuggestedAutomationJson,
                    LastDetectedAtUtc = DateTime.UtcNow,
                    FirstDetectedAtUtc = DateTime.UtcNow
                }, cancellationToken).ConfigureAwait(false);
            }
        }

        return detected.DistinctBy(d => d.Name).Take(10).ToList();
    }

    public async Task<IReadOnlyList<DetectedWorkflow>> GetRecentWorkflowsAsync(int limit = 20, CancellationToken cancellationToken = default)
    {
        var stored = await _workflowRepository.GetRecentAsync(limit, cancellationToken).ConfigureAwait(false);
        if (stored.Count > 0)
        {
            return stored.Select(s => new DetectedWorkflow
            {
                WorkflowId = s.WorkflowId,
                Name = s.Name,
                Steps = JsonSerializer.Deserialize<List<string>>(s.StepsJson) ?? [],
                OccurrenceCount = s.OccurrenceCount,
                Confidence = s.Confidence,
                LastDetectedAtUtc = s.LastDetectedAtUtc,
                SuggestedAutomationJson = s.SuggestedAutomationJson
            }).ToList();
        }

        return await DetectWorkflowsAsync(cancellationToken).ConfigureAwait(false);
    }
}
