using WinSpark.Domain.Entities;
using WinSpark.Domain.Enums;
using WinSpark.Domain.Interfaces.AI;
using WinSpark.Domain.Interfaces.Repositories;
using WinSpark.Domain.Models.AI;

namespace WinSpark.AI.Analysis;

public sealed class EventAnalysisEngine : IEventAnalysisEngine
{
    private readonly IEventRepository _eventRepository;
    private readonly IApplicationKnowledgeProfileService _profileService;

    public EventAnalysisEngine(IEventRepository eventRepository, IApplicationKnowledgeProfileService profileService)
    {
        _eventRepository = eventRepository;
        _profileService = profileService;
    }

    public async Task<EventAnalysisResult> AnalyzeEventAsync(EventEntity eventEntity, CancellationToken cancellationToken = default)
    {
        await _profileService.UpdateFromEventAsync(
            eventEntity.ProcessName,
            eventEntity.EventType.ToString(),
            eventEntity.WindowTitle,
            cancellationToken).ConfigureAwait(false);

        var importance = ScoreImportance(eventEntity);
        var priority = ScorePriority(eventEntity, importance);
        var actions = SuggestActions(eventEntity);
        var summary = $"[{eventEntity.EventType}] {eventEntity.ProcessName}: {eventEntity.WindowTitle}";

        return new EventAnalysisResult
        {
            EventType = eventEntity.EventType.ToString(),
            ProcessName = eventEntity.ProcessName,
            WindowTitle = eventEntity.WindowTitle,
            ImportanceScore = importance,
            PriorityScore = priority,
            SuggestedActions = actions,
            ContextSummary = summary
        };
    }

    public async Task<IReadOnlyList<EventAnalysisResult>> AnalyzeRecentEventsAsync(int limit = 20, CancellationToken cancellationToken = default)
    {
        var events = await _eventRepository.GetRecentAsync(limit, cancellationToken).ConfigureAwait(false);
        var results = new List<EventAnalysisResult>();
        foreach (var evt in events)
            results.Add(await AnalyzeEventAsync(evt, cancellationToken).ConfigureAwait(false));
        return results;
    }

    private static double ScoreImportance(EventEntity evt) => evt.EventType switch
    {
        EventTypeKind.ProcessStarted => 0.7,
        EventTypeKind.ProcessExited => 0.6,
        EventTypeKind.WindowOpened => 0.5,
        EventTypeKind.WindowClosed => 0.4,
        EventTypeKind.WindowActivated => 0.3,
        EventTypeKind.WindowTitleChanged => 0.6,
        _ => 0.2
    };

    private static double ScorePriority(EventEntity evt, double importance)
    {
        var recency = Math.Max(0, 1.0 - (DateTime.UtcNow - evt.OccurredAtUtc).TotalMinutes / 60.0);
        return Math.Min(1.0, (importance * 0.7) + (recency * 0.3));
    }

    private static IReadOnlyList<string> SuggestActions(EventEntity evt) => evt.EventType switch
    {
        EventTypeKind.WindowOpened => ["Capture context snapshot", "Check for automation opportunity"],
        EventTypeKind.WindowActivated => ["Update active application profile"],
        EventTypeKind.ProcessStarted => ["Begin application profiling"],
        EventTypeKind.WindowTitleChanged => ["Analyze page context change"],
        _ => ["Log event for pattern analysis"]
    };
}
