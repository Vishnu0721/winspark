namespace WinSpark.AI.Gateway;

public sealed class RateLimiter
{
    private readonly object _lock = new();
    private readonly Queue<DateTime> _timestamps = new();

    public bool TryAcquire(int maxPerMinute)
    {
        if (maxPerMinute <= 0)
            return true;

        lock (_lock)
        {
            var cutoff = DateTime.UtcNow.AddMinutes(-1);
            while (_timestamps.Count > 0 && _timestamps.Peek() < cutoff)
                _timestamps.Dequeue();

            if (_timestamps.Count >= maxPerMinute)
                return false;

            _timestamps.Enqueue(DateTime.UtcNow);
            return true;
        }
    }
}
