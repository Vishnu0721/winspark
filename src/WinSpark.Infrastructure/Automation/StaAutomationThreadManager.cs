using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using WinSpark.Domain.Interfaces.Automation;

namespace WinSpark.Infrastructure.Automation;

public sealed class StaAutomationThreadManager : IAutomationThreadManager
{
    private readonly ILogger<StaAutomationThreadManager> _logger;
    private readonly BlockingCollection<WorkItem> _queue = new();
    private readonly object _threadLock = new();
    private Thread? _staThread;
    private CancellationTokenSource? _cts;
    private long _totalProcessed;
    private long _failedRequests;
    private string? _lastError;
    private DateTime? _lastRequestUtc;
    private DateTime? _lastRestartUtc;
    private int _restartCount;
    private bool _disposed;

    public StaAutomationThreadManager(ILogger<StaAutomationThreadManager> logger)
    {
        _logger = logger;
        StartStaThread();
    }

    public bool IsHealthy => _staThread?.IsAlive == true && !_disposed;
    public int PendingRequestCount => _queue.Count;
    public DateTime? LastRestartUtc => _lastRestartUtc;
    public int RestartCount => _restartCount;

    public Task<T> InvokeAsync<T>(Func<T> work, CancellationToken cancellationToken = default)
    {
        EnsureHealthy();
        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        var item = new WorkItem(
            () => tcs.TrySetResult(work()),
            ex => tcs.TrySetException(ex),
            cancellationToken);

        if (!_queue.TryAdd(item))
            throw new InvalidOperationException("Automation queue is closed.");

        cancellationToken.Register(() => tcs.TrySetCanceled(cancellationToken));
        return tcs.Task;
    }

    public Task InvokeAsync(Action work, CancellationToken cancellationToken = default)
        => InvokeAsync(() => { work(); return true; }, cancellationToken);

    public AutomationThreadHealth GetHealth() => new()
    {
        IsRunning = IsHealthy,
        ManagedThreadId = _staThread?.ManagedThreadId ?? 0,
        ApartmentState = _staThread?.GetApartmentState() ?? ApartmentState.Unknown,
        PendingRequests = PendingRequestCount,
        TotalRequestsProcessed = Interlocked.Read(ref _totalProcessed),
        FailedRequests = Interlocked.Read(ref _failedRequests),
        LastRequestUtc = _lastRequestUtc,
        LastRestartUtc = _lastRestartUtc,
        RestartCount = _restartCount,
        LastError = _lastError
    };

    private void EnsureHealthy()
    {
        if (_disposed)
            throw new ObjectDisposedException(nameof(StaAutomationThreadManager));

        if (_staThread?.IsAlive != true)
            RestartStaThread();
    }

    private void StartStaThread()
    {
        lock (_threadLock)
        {
            _cts?.Cancel();
            _cts = new CancellationTokenSource();
            var token = _cts.Token;

            _staThread = new Thread(() => ProcessQueue(token))
            {
                Name = "winSpark-STA-Automation",
                IsBackground = true
            };
            _staThread.SetApartmentState(ApartmentState.STA);
            _staThread.Start();
            _lastRestartUtc = DateTime.UtcNow;
            _logger.LogInformation("STA automation thread started (Id={ThreadId})", _staThread.ManagedThreadId);
        }
    }

    private void RestartStaThread()
    {
        lock (_threadLock)
        {
            _restartCount++;
            _logger.LogWarning("Restarting STA automation thread (attempt {Count})", _restartCount);
            StartStaThread();
        }
    }

    private void ProcessQueue(CancellationToken cancellationToken)
    {
        try
        {
            foreach (var item in _queue.GetConsumingEnumerable(cancellationToken))
            {
                if (item.CancellationToken.IsCancellationRequested)
                {
                    item.SetCanceled();
                    continue;
                }

                try
                {
                    item.Execute();
                    Interlocked.Increment(ref _totalProcessed);
                    _lastRequestUtc = DateTime.UtcNow;
                }
                catch (Exception ex)
                {
                    Interlocked.Increment(ref _failedRequests);
                    _lastError = ex.Message;
                    item.SetException(ex);
                    _logger.LogError(ex, "STA automation work item failed");
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Expected on shutdown.
        }
        catch (Exception ex)
        {
            _lastError = ex.Message;
            _logger.LogCritical(ex, "STA automation thread crashed; scheduling restart");
            if (!_disposed)
                Task.Run(() => RestartStaThread());
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _queue.CompleteAdding();
        _cts?.Cancel();
        _staThread?.Join(TimeSpan.FromSeconds(5));
        _cts?.Dispose();
        _queue.Dispose();
    }

    private sealed class WorkItem
    {
        private readonly Action _execute;
        private readonly Action<Exception> _onException;
        public CancellationToken CancellationToken { get; }

        public WorkItem(Action execute, Action<Exception> onException, CancellationToken cancellationToken)
        {
            _execute = execute;
            _onException = onException;
            CancellationToken = cancellationToken;
        }

        public void Execute() => _execute();
        public void SetException(Exception ex) => _onException(ex);
        public void SetCanceled() => _onException(new OperationCanceledException());
    }
}
