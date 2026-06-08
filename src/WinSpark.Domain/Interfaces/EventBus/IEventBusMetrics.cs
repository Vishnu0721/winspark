namespace WinSpark.Domain.Interfaces.EventBus;

public interface IEventBusMetrics
{
    long TotalPublished { get; }
    long TotalHandlerFailures { get; }
    long TotalDeadLetters { get; }
    long TotalSlowHandlers { get; }
    double AverageHandlerDurationMs { get; }
    IReadOnlyList<DeadLetterEntry> RecentDeadLetters { get; }
}

public sealed class DeadLetterEntry
{
    public string EventType { get; init; } = string.Empty;
    public string HandlerName { get; init; } = string.Empty;
    public string ErrorMessage { get; init; } = string.Empty;
    public DateTime OccurredAtUtc { get; init; }
}
