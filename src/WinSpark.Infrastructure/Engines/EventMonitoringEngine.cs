using System.Collections.Concurrent;
using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using WinSpark.Domain.Constants;
using WinSpark.Domain.Entities;
using WinSpark.Domain.Enums;
using WinSpark.Domain.Interfaces.Engines;
using WinSpark.Domain.Interfaces.EventBus;
using WinSpark.Domain.Interfaces.Repositories;
using WinSpark.Domain.Models;
using WinSpark.Infrastructure.EventBus;

namespace WinSpark.Infrastructure.Engines;

public sealed class EventMonitoringEngine : IEventMonitoringEngine, IDisposable
{
    private readonly IWindowDiscoveryEngine _discoveryEngine;
    private readonly IEventRepository _eventRepository;
    private readonly IApplicationRepository _applicationRepository;
    private readonly IApplicationSnapshotRepository _snapshotRepository;
    private readonly IEventBus _eventBus;
    private readonly ILogger<EventMonitoringEngine> _logger;

    private readonly ConcurrentQueue<EventEntity> _recentEvents = new();
    private readonly Channel<WindowDiscoverySnapshot> _snapshotChannel;
    private readonly object _stateLock = new();
    private DateTime _lastPeriodicSnapshotUtc = DateTime.MinValue;
    private static readonly TimeSpan PeriodicSnapshotInterval = TimeSpan.FromSeconds(WinSparkConstants.SnapshotPersistIntervalSeconds);

    private Dictionary<long, TrackedWindow> _trackedWindows = new();
    private HashSet<int> _trackedProcesses = new();
    private CancellationTokenSource? _cts;
    private Task? _consumerTask;
    private bool _isRunning;

    public event EventHandler<EventEntity>? EventDetected;

    public IReadOnlyList<EventEntity> RecentEvents
    {
        get { return _recentEvents.ToArray().Reverse().ToList(); }
    }

    public bool IsRunning => _isRunning;

    public EventMonitoringEngine(
        IWindowDiscoveryEngine discoveryEngine,
        IEventRepository eventRepository,
        IApplicationRepository applicationRepository,
        IApplicationSnapshotRepository snapshotRepository,
        IEventBus eventBus,
        ILogger<EventMonitoringEngine> logger)
    {
        _discoveryEngine = discoveryEngine;
        _eventRepository = eventRepository;
        _applicationRepository = applicationRepository;
        _snapshotRepository = snapshotRepository;
        _eventBus = eventBus;
        _logger = logger;

        _snapshotChannel = Channel.CreateBounded<WindowDiscoverySnapshot>(new BoundedChannelOptions(1)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true,
            SingleWriter = false
        });
    }

    public Task StartAsync(CancellationToken cancellationToken = default)
    {
        if (_isRunning)
            return Task.CompletedTask;

        _cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _discoveryEngine.SnapshotUpdated += OnSnapshotUpdated;
        _consumerTask = ConsumeSnapshotsAsync(_cts.Token);
        _isRunning = true;
        _logger.LogInformation("Event Monitoring Engine started");
        return Task.CompletedTask;
    }

    public async Task StopAsync(CancellationToken cancellationToken = default)
    {
        if (!_isRunning)
            return;

        _discoveryEngine.SnapshotUpdated -= OnSnapshotUpdated;
        _isRunning = false;

        _snapshotChannel.Writer.TryComplete();

        if (_cts is not null)
        {
            await _cts.CancelAsync().ConfigureAwait(false);
            _cts.Dispose();
            _cts = null;
        }

        if (_consumerTask is not null)
        {
            try { await _consumerTask.ConfigureAwait(false); }
            catch (OperationCanceledException) { }
        }

        _logger.LogInformation("Event Monitoring Engine stopped");
    }

    public async Task<IReadOnlyList<EventEntity>> GetRecentEventsAsync(int count = 100, CancellationToken cancellationToken = default)
    {
        return await _eventRepository.GetRecentAsync(count, cancellationToken).ConfigureAwait(false);
    }

    private void OnSnapshotUpdated(object? sender, WindowDiscoverySnapshot snapshot)
    {
        if (!_isRunning)
            return;

        _snapshotChannel.Writer.TryWrite(snapshot);
    }

    private async Task ConsumeSnapshotsAsync(CancellationToken cancellationToken)
    {
        try
        {
            await foreach (var snapshot in _snapshotChannel.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
            {
                if (!_isRunning)
                    break;

                try
                {
                    await ProcessSnapshotAsync(snapshot, cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Failed to process discovery snapshot for events");
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Expected on shutdown.
        }
    }

    private async Task ProcessSnapshotAsync(WindowDiscoverySnapshot snapshot, CancellationToken cancellationToken)
    {
        var currentWindows = snapshot.Windows.ToDictionary(w => w.Handle);
        var currentProcesses = snapshot.Windows.Select(w => w.ProcessId).ToHashSet();

        List<EventEntity> detectedEvents;
        HashSet<long> eventWindowHandles;

        lock (_stateLock)
        {
            var previousWindows = _trackedWindows;
            var previousProcesses = _trackedProcesses;
            detectedEvents = new List<EventEntity>();
            eventWindowHandles = new HashSet<long>();

            foreach (var window in snapshot.Windows)
            {
                if (!previousWindows.TryGetValue(window.Handle, out var previous))
                {
                    detectedEvents.Add(CreateEvent(EventTypeKind.WindowOpened, window));
                    eventWindowHandles.Add(window.Handle);
                }
                else if (!string.Equals(previous.Title, window.Title, StringComparison.Ordinal))
                {
                    detectedEvents.Add(CreateEvent(EventTypeKind.WindowTitleChanged, window,
                        $"Title changed from '{previous.Title}' to '{window.Title}'"));
                    eventWindowHandles.Add(window.Handle);
                }

                if (window.IsActive && (!previousWindows.TryGetValue(window.Handle, out var tracked) || !tracked.WasActive))
                {
                    detectedEvents.Add(CreateEvent(EventTypeKind.WindowActivated, window));
                    eventWindowHandles.Add(window.Handle);
                }
            }

            foreach (var previous in previousWindows.Values)
            {
                if (!currentWindows.ContainsKey(previous.Handle))
                {
                    detectedEvents.Add(new EventEntity
                    {
                        EventType = EventTypeKind.WindowClosed,
                        ProcessName = previous.ProcessName,
                        ProcessId = previous.ProcessId,
                        WindowHandle = previous.Handle,
                        WindowTitle = previous.Title,
                        Details = "Window no longer visible",
                        OccurredAtUtc = DateTime.UtcNow
                    });
                    eventWindowHandles.Add(previous.Handle);
                }
            }

            foreach (var processId in currentProcesses)
            {
                if (!previousProcesses.Contains(processId))
                {
                    var window = snapshot.Windows.FirstOrDefault(w => w.ProcessId == processId);
                    if (window is not null)
                    {
                        detectedEvents.Add(CreateEvent(EventTypeKind.ProcessStarted, window));
                        eventWindowHandles.Add(window.Handle);
                    }
                }
            }

            foreach (var processId in previousProcesses)
            {
                if (!currentProcesses.Contains(processId))
                {
                    var previous = previousWindows.Values.FirstOrDefault(w => w.ProcessId == processId);
                    detectedEvents.Add(new EventEntity
                    {
                        EventType = EventTypeKind.ProcessExited,
                        ProcessName = previous?.ProcessName ?? "unknown.exe",
                        ProcessId = processId,
                        WindowHandle = previous?.Handle ?? 0,
                        WindowTitle = previous?.Title ?? string.Empty,
                        Details = "Process no longer has visible windows",
                        OccurredAtUtc = DateTime.UtcNow
                    });
                }
            }

            _trackedWindows = snapshot.Windows.ToDictionary(
                w => w.Handle,
                w => new TrackedWindow(w.Handle, w.Title, w.ProcessName, w.ProcessId, w.IsActive));
            _trackedProcesses = currentProcesses;
        }

        foreach (var evt in detectedEvents)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await PublishEventAsync(evt, cancellationToken).ConfigureAwait(false);
        }

        if (detectedEvents.Count > 0)
        {
            var relatedWindows = snapshot.Windows.Where(w => eventWindowHandles.Contains(w.Handle)).ToList();
            await PersistSnapshotsAsync(relatedWindows, snapshot.CapturedAtUtc, cancellationToken).ConfigureAwait(false);
        }
        else if (ShouldPersistPeriodicSnapshot())
        {
            var sample = snapshot.Windows.Where(w => w.IsActive).Take(5).ToList();
            if (sample.Count > 0)
                await PersistSnapshotsAsync(sample, snapshot.CapturedAtUtc, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task PersistSnapshotsAsync(IReadOnlyList<WindowInfo> windows, DateTime capturedAtUtc, CancellationToken cancellationToken)
    {
        foreach (var window in windows)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var appId = await _applicationRepository.UpsertAsync(new ApplicationEntity
                {
                    ProcessName = window.ProcessName,
                    FriendlyName = window.FriendlyName,
                    ExecutablePath = window.ExecutablePath,
                    FirstSeenUtc = DateTime.UtcNow,
                    LastSeenUtc = DateTime.UtcNow
                }, cancellationToken).ConfigureAwait(false);

                await _snapshotRepository.InsertAsync(new ApplicationSnapshotEntity
                {
                    ApplicationId = appId,
                    WindowHandle = window.Handle,
                    WindowTitle = window.Title,
                    ProcessName = window.ProcessName,
                    ProcessId = window.ProcessId,
                    MemoryBytes = window.MemoryBytes,
                    CpuPercent = window.CpuPercent,
                    WindowState = window.WindowState,
                    IsActive = window.IsActive,
                    CapturedAtUtc = capturedAtUtc
                }, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to persist snapshot for window {Handle}", window.Handle);
            }
        }
    }

    private async Task PublishEventAsync(EventEntity evt, CancellationToken cancellationToken)
    {
        evt.Id = await _eventRepository.InsertAsync(evt, cancellationToken).ConfigureAwait(false);

        _recentEvents.Enqueue(evt);
        while (_recentEvents.Count > WinSparkConstants.RecentEventsCapacity)
            _recentEvents.TryDequeue(out _);

        _logger.LogInformation(
            "Event detected: {EventType} - {ProcessName} ({ProcessId}) - {Title}",
            evt.EventType,
            evt.ProcessName,
            evt.ProcessId,
            evt.WindowTitle);

        EventDetected?.Invoke(this, evt);

        try
        {
            await _eventBus.PublishAsync(EventBusPublisher.FromWindowEvent(evt), cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to publish event to event bus");
        }
    }

    private bool ShouldPersistPeriodicSnapshot()
    {
        var now = DateTime.UtcNow;
        if (now - _lastPeriodicSnapshotUtc < PeriodicSnapshotInterval)
            return false;

        _lastPeriodicSnapshotUtc = now;
        return true;
    }

    private static EventEntity CreateEvent(EventTypeKind type, WindowInfo window, string? details = null) => new()
    {
        EventType = type,
        ProcessName = window.ProcessName,
        ProcessId = window.ProcessId,
        WindowHandle = window.Handle,
        WindowTitle = window.Title,
        Details = details ?? string.Empty,
        OccurredAtUtc = DateTime.UtcNow
    };

    public void Dispose()
    {
        _discoveryEngine.SnapshotUpdated -= OnSnapshotUpdated;
        _snapshotChannel.Writer.TryComplete();
        _cts?.Cancel();
        _cts?.Dispose();
    }

    private sealed record TrackedWindow(long Handle, string Title, string ProcessName, int ProcessId, bool WasActive);
}
