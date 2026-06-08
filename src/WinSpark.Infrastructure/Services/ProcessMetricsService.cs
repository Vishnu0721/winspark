using System.Collections.Concurrent;
using System.Diagnostics;

namespace WinSpark.Infrastructure.Services;

public sealed class ProcessMetricsService : IDisposable
{
    private readonly ConcurrentDictionary<int, ProcessMetricSample> _samples = new();

    public ProcessMetricResult GetMetrics(int processId)
    {
        try
        {
            using var process = Process.GetProcessById(processId);
            var memoryBytes = process.WorkingSet64;
            DateTime? startTime = null;

            try
            {
                startTime = process.StartTime.ToUniversalTime();
            }
            catch
            {
                // Access denied for some system processes.
            }

            var cpuPercent = CalculateCpuPercent(processId, process);
            return new ProcessMetricResult(memoryBytes, cpuPercent, startTime);
        }
        catch
        {
            return ProcessMetricResult.Empty;
        }
    }

    private double CalculateCpuPercent(int processId, Process process)
    {
        var now = DateTime.UtcNow;
        var totalProcessorTime = process.TotalProcessorTime;

        if (!_samples.TryGetValue(processId, out var previous))
        {
            _samples[processId] = new ProcessMetricSample(totalProcessorTime, now);
            return 0;
        }

        var elapsed = (now - previous.Timestamp).TotalSeconds;
        if (elapsed <= 0)
            return previous.LastCpuPercent;

        var cpuUsed = (totalProcessorTime - previous.CpuTime).TotalMilliseconds;
        var cpuPercent = cpuUsed / (elapsed * 1000 * Environment.ProcessorCount) * 100;
        cpuPercent = Math.Clamp(cpuPercent, 0, 100);

        _samples[processId] = new ProcessMetricSample(totalProcessorTime, now, cpuPercent);
        return cpuPercent;
    }

    public void PruneStaleSamples(IReadOnlySet<int> activeProcessIds)
    {
        foreach (var key in _samples.Keys)
        {
            if (!activeProcessIds.Contains(key))
                _samples.TryRemove(key, out _);
        }
    }

    public void Dispose()
    {
        _samples.Clear();
    }

    private sealed record ProcessMetricSample(TimeSpan CpuTime, DateTime Timestamp, double LastCpuPercent = 0);
}

public readonly record struct ProcessMetricResult(long MemoryBytes, double CpuPercent, DateTime? StartTimeUtc)
{
    public static ProcessMetricResult Empty => new(0, 0, null);
}
