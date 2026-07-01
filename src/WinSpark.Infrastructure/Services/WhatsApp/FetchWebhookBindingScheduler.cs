using System.Collections.Concurrent;
using WinSpark.Domain.Entities;
using WinSpark.Domain.Models.Connectors;

namespace WinSpark.Infrastructure.Services.WhatsApp;

/// <summary>Independent per-binding poll timers with concurrent-tick protection.</summary>
public sealed class FetchWebhookBindingScheduler : IDisposable
{
    private const int StaggerMsPerBinding = 3000;

    private readonly ConcurrentDictionary<string, Timer> _timers = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _pollLocks = new(StringComparer.Ordinal);
    private bool _relayEnabled;
    private bool _pollingSuspended;

    public event Func<string, CancellationToken, Task>? BindingPollRequested;

    public void SetRelayEnabled(bool enabled) => _relayEnabled = enabled;

    public void SetPollingSuspended(bool suspended) => _pollingSuspended = suspended;

    public bool IsPollingSuspended => _pollingSuspended;

    public void SyncBindings(IReadOnlyList<WhatsAppFetchBindingEntity> bindings)
    {
        var active = new HashSet<string>(StringComparer.Ordinal);
        if (_relayEnabled)
        {
            var enabled = bindings
                .Where(b => b.IsEnabled)
                .OrderBy(b => b.GroupName, StringComparer.OrdinalIgnoreCase)
                .ToList();

            for (var i = 0; i < enabled.Count; i++)
            {
                var binding = enabled[i];
                active.Add(binding.BindingId);
                StartOrUpdate(binding.BindingId, binding.PollIntervalSeconds, i * StaggerMsPerBinding);
            }
        }

        foreach (var id in _timers.Keys.Where(id => !active.Contains(id)).ToList())
            StopBinding(id);
    }

    public void StartOrUpdate(string bindingId, int pollIntervalSeconds, int initialDelayMs = 0)
    {
        var intervalMs = (int)TimeSpan.FromSeconds(Math.Max(FetchWebhookDefaults.MinPollIntervalSeconds, pollIntervalSeconds)).TotalMilliseconds;
        var dueMs = Math.Max(0, initialDelayMs);
        _timers.AddOrUpdate(
            bindingId,
            _ => new Timer(OnTick, bindingId, dueMs > 0 ? dueMs : intervalMs, intervalMs),
            (_, timer) =>
            {
                timer.Change(intervalMs, intervalMs);
                return timer;
            });
    }

    public void StopBinding(string bindingId)
    {
        if (_timers.TryRemove(bindingId, out var timer))
            timer.Dispose();
    }

    public Task PollNowAsync(string bindingId, CancellationToken cancellationToken) =>
        RequestPollAsync(bindingId, cancellationToken);

    private void OnTick(object? state)
    {
        if (_pollingSuspended)
            return;

        if (state is string bindingId)
            _ = RequestPollAsync(bindingId, CancellationToken.None);
    }

    private async Task RequestPollAsync(string bindingId, CancellationToken cancellationToken)
    {
        var gate = _pollLocks.GetOrAdd(bindingId, _ => new SemaphoreSlim(1, 1));
        if (!await gate.WaitAsync(0, cancellationToken).ConfigureAwait(false))
            return;

        try
        {
            if (BindingPollRequested is not null)
                await BindingPollRequested(bindingId, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            gate.Release();
        }
    }

    public void Dispose()
    {
        foreach (var id in _timers.Keys.ToList())
            StopBinding(id);
    }
}
