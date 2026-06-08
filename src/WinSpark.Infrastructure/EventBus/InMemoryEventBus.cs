using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.Extensions.Logging;
using WinSpark.Domain.Constants;
using WinSpark.Domain.Enums;
using WinSpark.Domain.Interfaces.EventBus;
using WinSpark.Domain.Interfaces.Repositories;
using WinSpark.Domain.Models;

namespace WinSpark.Infrastructure.EventBus;

public sealed class InMemoryEventBus : IEventBus, IEventBusMetrics, IDisposable
{
    private readonly ILogger<InMemoryEventBus> _logger;
    private readonly ILogRepository? _logRepository;
    private readonly ConcurrentDictionary<Guid, Subscription> _subscriptions = new();
    private readonly ConcurrentQueue<DeadLetterEntry> _deadLetters = new();
    private long _totalPublished;
    private long _totalHandlerFailures;
    private long _totalDeadLetters;
    private long _totalSlowHandlers;
    private long _totalHandlerDurationMs;
    private long _handlerInvocationCount;

    public InMemoryEventBus(ILogger<InMemoryEventBus> logger, ILogRepository? logRepository = null)
    {
        _logger = logger;
        _logRepository = logRepository;
    }

    public long TotalPublished => Interlocked.Read(ref _totalPublished);
    public long TotalHandlerFailures => Interlocked.Read(ref _totalHandlerFailures);
    public long TotalDeadLetters => Interlocked.Read(ref _totalDeadLetters);
    public long TotalSlowHandlers => Interlocked.Read(ref _totalSlowHandlers);
    public double AverageHandlerDurationMs
    {
        get
        {
            var count = Interlocked.Read(ref _handlerInvocationCount);
            return count == 0 ? 0 : (double)Interlocked.Read(ref _totalHandlerDurationMs) / count;
        }
    }

    public IReadOnlyList<DeadLetterEntry> RecentDeadLetters => _deadLetters.ToArray().Reverse().Take(100).ToList();

    public async Task PublishAsync(BusEvent busEvent, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(busEvent);
        Interlocked.Increment(ref _totalPublished);

        var handlers = _subscriptions.Values
            .Where(s => s.Matches(busEvent))
            .ToList();

        foreach (var subscription in handlers)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var sw = Stopwatch.StartNew();

            try
            {
                using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeoutCts.CancelAfter(WinSparkConstants.EventBusHandlerTimeoutMs);

                await subscription.Handler(busEvent, timeoutCts.Token).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Interlocked.Increment(ref _totalHandlerFailures);
                await RecordDeadLetterAsync(busEvent.EventType, subscription.Name, ex.Message).ConfigureAwait(false);
                _logger.LogError(ex, "Event bus handler '{Handler}' failed for {EventType}", subscription.Name, busEvent.EventType);
            }
            finally
            {
                sw.Stop();
                Interlocked.Add(ref _totalHandlerDurationMs, sw.ElapsedMilliseconds);
                Interlocked.Increment(ref _handlerInvocationCount);

                if (sw.ElapsedMilliseconds > WinSparkConstants.EventBusSlowHandlerThresholdMs)
                {
                    Interlocked.Increment(ref _totalSlowHandlers);
                    _logger.LogWarning("Slow event handler '{Handler}' took {ElapsedMs}ms for {EventType}",
                        subscription.Name, sw.ElapsedMilliseconds, busEvent.EventType);
                }
            }
        }
    }

    public IDisposable Subscribe(string? eventType, Func<BusEvent, CancellationToken, Task> handler)
    {
        var name = eventType ?? "AllEvents";
        var subscription = new Subscription(Guid.NewGuid(), eventType, null, handler, name);
        _subscriptions[subscription.Id] = subscription;
        return new SubscriptionHandle(this, subscription.Id);
    }

    public IDisposable SubscribeCategory(BusEventCategory category, Func<BusEvent, CancellationToken, Task> handler)
    {
        var subscription = new Subscription(Guid.NewGuid(), null, category, handler, $"Category:{category}");
        _subscriptions[subscription.Id] = subscription;
        return new SubscriptionHandle(this, subscription.Id);
    }

    private async Task RecordDeadLetterAsync(string eventType, string handlerName, string error)
    {
        Interlocked.Increment(ref _totalDeadLetters);
        var entry = new DeadLetterEntry
        {
            EventType = eventType,
            HandlerName = handlerName,
            ErrorMessage = error,
            OccurredAtUtc = DateTime.UtcNow
        };

        _deadLetters.Enqueue(entry);
        while (_deadLetters.Count > 500)
            _deadLetters.TryDequeue(out _);

        if (_logRepository is not null)
        {
            try
            {
                await _logRepository.InsertAsync(new Domain.Entities.LogEntity
                {
                    Level = "Error",
                    Message = $"Dead letter: {eventType} / {handlerName} — {error}",
                    Source = "EventBus",
                    TimestampUtc = DateTime.UtcNow
                }).ConfigureAwait(false);
            }
            catch
            {
                // Avoid recursive failure.
            }
        }
    }

    private void Unsubscribe(Guid id) => _subscriptions.TryRemove(id, out _);

    public void Dispose() => _subscriptions.Clear();

    private sealed record Subscription(Guid Id, string? EventType, BusEventCategory? Category, Func<BusEvent, CancellationToken, Task> Handler, string Name)
    {
        public bool Matches(BusEvent busEvent)
        {
            if (Category.HasValue && busEvent.Category != Category.Value)
                return false;

            if (!string.IsNullOrEmpty(EventType) && !string.Equals(busEvent.EventType, EventType, StringComparison.OrdinalIgnoreCase))
                return false;

            return true;
        }
    }

    private sealed class SubscriptionHandle(InMemoryEventBus bus, Guid id) : IDisposable
    {
        public void Dispose() => bus.Unsubscribe(id);
    }
}
