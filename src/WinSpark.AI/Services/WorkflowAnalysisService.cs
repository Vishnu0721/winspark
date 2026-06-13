using System.Text.Json;
using Microsoft.Extensions.Logging;
using WinSpark.AI.Providers;
using WinSpark.Domain.Constants;
using WinSpark.Domain.Interfaces.AI;
using WinSpark.Domain.Interfaces.Engines;
using WinSpark.Domain.Interfaces.Repositories;
using WinSpark.Domain.Models.AI;

namespace WinSpark.AI.Services;

public sealed class WorkflowAnalysisService : IWorkflowAnalysisService
{
    private readonly IEventMonitoringEngine _eventEngine;
    private readonly IAIGateway _gateway;
    private readonly IAISafetyService _safetyService;
    private readonly IWorkflowInsightRepository _insightRepository;
    private readonly ISettingsRepository _settingsRepository;
    private readonly ILogger<WorkflowAnalysisService> _logger;

    public WorkflowAnalysisService(
        IEventMonitoringEngine eventEngine,
        IAIGateway gateway,
        IAISafetyService safetyService,
        IWorkflowInsightRepository insightRepository,
        ISettingsRepository settingsRepository,
        ILogger<WorkflowAnalysisService> logger)
    {
        _eventEngine = eventEngine;
        _gateway = gateway;
        _safetyService = safetyService;
        _insightRepository = insightRepository;
        _settingsRepository = settingsRepository;
        _logger = logger;
    }

    public async Task<IReadOnlyList<WorkflowInsight>> AnalyzeRecentActivityAsync(int eventLimit = 100, CancellationToken cancellationToken = default)
    {
        var events = await _eventEngine.GetRecentEventsAsync(eventLimit, cancellationToken).ConfigureAwait(false);
        if (events.Count < 4)
            return [];

        var sequence = events
            .OrderBy(e => e.OccurredAtUtc)
            .Select(e => e.ProcessName.Replace(".exe", "", StringComparison.OrdinalIgnoreCase))
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .ToList();

        if (_gateway.IsEnabled)
        {
            var aiInsights = await TryAiWorkflowAnalysisAsync(sequence, cancellationToken).ConfigureAwait(false);
            if (aiInsights.Count > 0)
            {
                foreach (var insight in aiInsights)
                    await PersistInsightAsync(insight, cancellationToken).ConfigureAwait(false);
                await _safetyService.LogAuditAsync("ai.workflow_analysis", $"Detected {aiInsights.Count} workflow(s)", cancellationToken).ConfigureAwait(false);
                return aiInsights;
            }
        }

        return DetectHeuristicWorkflows(sequence);
    }

    public async Task<IReadOnlyList<WorkflowInsight>> GetStoredInsightsAsync(int limit = 20, CancellationToken cancellationToken = default)
    {
        var stored = await _insightRepository.GetRecentAsync(limit, cancellationToken).ConfigureAwait(false);
        return stored.Select(e => new WorkflowInsight
        {
            InsightId = e.InsightId,
            Name = e.Name,
            Description = e.Description,
            Confidence = e.Confidence,
            Steps = Domain.Utilities.JsonStringListParser.Parse(e.StepsJson),
            FirstSeenUtc = e.FirstSeenUtc,
            LastSeenUtc = e.LastSeenUtc,
            Occurrences = e.Occurrences,
            AiReasoning = e.AiReasoning
        }).ToList();
    }

    private async Task<List<WorkflowInsight>> TryAiWorkflowAnalysisAsync(List<string> sequence, CancellationToken cancellationToken)
    {
        try
        {
            var unique = sequence.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var prompt =
                "Analyze this application switching sequence from a Windows desktop user session.\n" +
                "Identify repeated workflows. Respond with JSON only:\n" +
                "{ \"workflows\": [{ \"name\": \"...\", \"description\": \"...\", \"confidence\": 0.0-1.0, \"steps\": [\"app1\",\"app2\"], \"reasoning\": \"...\" }] }\n\n" +
                $"Sequence (most recent last): {string.Join(" → ", unique.Take(30))}\n" +
                $"Full event count: {sequence.Count}";

            var model = await _settingsRepository.GetValueAsync(WinSparkConstants.SettingsAiDefaultModel, cancellationToken).ConfigureAwait(false);
            var result = await _gateway.CompleteChatAsync(new ChatCompletionRequest
            {
                SystemPrompt = "You detect desktop productivity workflows. JSON only.",
                Messages = [new ChatMessage { Role = "user", Content = _safetyService.FilterSensitiveData(prompt) }],
                MaxTokens = 1024,
                Temperature = 0.2,
                Model = GPT55TurboProvider.NormalizeModelName(string.IsNullOrWhiteSpace(model) ? null : model)
            }, cancellationToken).ConfigureAwait(false);

            if (!result.Success) return [];

            var start = result.Content.IndexOf('{');
            var end = result.Content.LastIndexOf('}');
            if (start < 0 || end <= start) return [];

            using var doc = JsonDocument.Parse(result.Content[start..(end + 1)]);
            if (!doc.RootElement.TryGetProperty("workflows", out var workflows) || workflows.ValueKind != JsonValueKind.Array)
                return [];

            var insights = new List<WorkflowInsight>();
            foreach (var wf in workflows.EnumerateArray())
            {
                var steps = wf.TryGetProperty("steps", out var stepsEl) && stepsEl.ValueKind == JsonValueKind.Array
                    ? stepsEl.EnumerateArray().Select(s => s.GetString() ?? "").Where(s => s.Length > 0).ToList()
                    : [];
                if (steps.Count < 2) continue;

                insights.Add(new WorkflowInsight
                {
                    Name = wf.TryGetProperty("name", out var n) ? n.GetString() ?? "Workflow" : "Workflow",
                    Description = wf.TryGetProperty("description", out var d) ? d.GetString() ?? "" : "",
                    Confidence = wf.TryGetProperty("confidence", out var c) ? c.GetDouble() : 0.7,
                    Steps = steps,
                    AiReasoning = wf.TryGetProperty("reasoning", out var r) ? r.GetString() : result.Content,
                    Occurrences = CountOccurrences(sequence, steps)
                });
            }

            return insights;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "AI workflow analysis failed");
            return [];
        }
    }

    private static List<WorkflowInsight> DetectHeuristicWorkflows(List<string> sequence)
    {
        var insights = new List<WorkflowInsight>();
        for (var len = 2; len <= 4; len++)
        {
            var patterns = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i <= sequence.Count - len; i++)
            {
                var key = string.Join("→", sequence.Skip(i).Take(len));
                patterns[key] = patterns.GetValueOrDefault(key) + 1;
            }

            foreach (var (pattern, count) in patterns.Where(p => p.Value >= 2))
            {
                var steps = pattern.Split('→');
                insights.Add(new WorkflowInsight
                {
                    Name = $"Repeated workflow: {string.Join(" → ", steps)}",
                    Description = $"Detected {count} occurrences of this application sequence.",
                    Confidence = Math.Min(0.9, 0.4 + count * 0.1),
                    Steps = steps,
                    Occurrences = count
                });
            }
        }

        return insights.DistinctBy(i => i.Name).Take(5).ToList();
    }

    private static int CountOccurrences(List<string> sequence, IReadOnlyList<string> steps)
    {
        var count = 0;
        for (var i = 0; i <= sequence.Count - steps.Count; i++)
        {
            if (steps.Select((s, idx) => sequence[i + idx].Equals(s, StringComparison.OrdinalIgnoreCase)).All(x => x))
                count++;
        }
        return Math.Max(1, count);
    }

    private async Task PersistInsightAsync(WorkflowInsight insight, CancellationToken cancellationToken)
    {
        await _insightRepository.UpsertAsync(new Domain.Entities.WorkflowInsightEntity
        {
            InsightId = insight.InsightId,
            Name = insight.Name,
            Description = insight.Description,
            Confidence = insight.Confidence,
            StepsJson = JsonSerializer.Serialize(insight.Steps),
            FirstSeenUtc = insight.FirstSeenUtc,
            LastSeenUtc = insight.LastSeenUtc,
            Occurrences = insight.Occurrences,
            AiReasoning = insight.AiReasoning
        }, cancellationToken).ConfigureAwait(false);
    }
}
