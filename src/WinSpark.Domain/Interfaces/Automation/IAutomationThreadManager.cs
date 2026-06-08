namespace WinSpark.Domain.Interfaces.Automation;

public interface IAutomationThreadManager : IDisposable
{
    bool IsHealthy { get; }
    int PendingRequestCount { get; }
    DateTime? LastRestartUtc { get; }
    int RestartCount { get; }

    Task<T> InvokeAsync<T>(Func<T> work, CancellationToken cancellationToken = default);
    Task InvokeAsync(Action work, CancellationToken cancellationToken = default);
    AutomationThreadHealth GetHealth();
}

public sealed class AutomationThreadHealth
{
    public bool IsRunning { get; init; }
    public int ManagedThreadId { get; init; }
    public ApartmentState ApartmentState { get; init; }
    public int PendingRequests { get; init; }
    public long TotalRequestsProcessed { get; init; }
    public long FailedRequests { get; init; }
    public DateTime? LastRequestUtc { get; init; }
    public DateTime? LastRestartUtc { get; init; }
    public int RestartCount { get; init; }
    public string? LastError { get; init; }
}
