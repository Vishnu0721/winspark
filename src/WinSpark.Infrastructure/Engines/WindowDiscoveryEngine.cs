using System.Diagnostics;
using Microsoft.Extensions.Logging;
using WinSpark.Domain.Constants;
using WinSpark.Domain.Interfaces.Engines;
using WinSpark.Domain.Interfaces.Services;
using WinSpark.Domain.Models;
using WinSpark.Domain.Utilities;
using WinSpark.Infrastructure.Native;
using WinSpark.Infrastructure.Services;
using WinSpark.Infrastructure.Services.WhatsApp;

namespace WinSpark.Infrastructure.Engines;

public sealed class WindowDiscoveryEngine : IWindowDiscoveryEngine, IDisposable
{
    private readonly WindowEnumerator _windowEnumerator = new();
    private readonly ProcessMetricsService _processMetrics = new();
    private readonly ApplicationIconService _iconService = new();
    private readonly IApplicationNameFormatter _nameFormatter;
    private readonly ILogger<WindowDiscoveryEngine> _logger;

    private readonly SemaphoreSlim _discoveryLock = new(1, 1);
    private CancellationTokenSource? _cts;
    private Task? _discoveryLoop;
    private WindowDiscoverySnapshot? _currentSnapshot;

    public event EventHandler<WindowDiscoverySnapshot>? SnapshotUpdated;

    public WindowDiscoverySnapshot? CurrentSnapshot => _currentSnapshot;
    public bool IsRunning { get; private set; }

    public WindowDiscoveryEngine(
        IApplicationNameFormatter nameFormatter,
        ILogger<WindowDiscoveryEngine> logger)
    {
        _nameFormatter = nameFormatter;
        _logger = logger;
    }

    public Task StartAsync(CancellationToken cancellationToken = default)
    {
        if (IsRunning)
            return Task.CompletedTask;

        _cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        IsRunning = true;
        _discoveryLoop = RunDiscoveryLoopAsync(_cts.Token);
        _logger.LogInformation("Window Discovery Engine started");
        return Task.CompletedTask;
    }

    public async Task StopAsync(CancellationToken cancellationToken = default)
    {
        if (!IsRunning)
            return;

        IsRunning = false;
        if (_cts is not null)
        {
            await _cts.CancelAsync().ConfigureAwait(false);
            _cts.Dispose();
            _cts = null;
        }

        if (_discoveryLoop is not null)
        {
            try
            {
                await _discoveryLoop.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Expected on shutdown.
            }
        }

        _logger.LogInformation("Window Discovery Engine stopped");
    }

    public async Task<WindowDiscoverySnapshot> DiscoverAsync(CancellationToken cancellationToken = default)
    {
        await _discoveryLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var snapshot = await DiscoverInternalAsync(cancellationToken).ConfigureAwait(false);
            _currentSnapshot = snapshot;
            return snapshot;
        }
        finally
        {
            _discoveryLock.Release();
        }
    }

    private async Task RunDiscoveryLoopAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                var snapshot = await DiscoverAsync(cancellationToken).ConfigureAwait(false);
                _currentSnapshot = snapshot;
                SnapshotUpdated?.Invoke(this, snapshot);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Window discovery cycle failed");
            }

            try
            {
                await Task.Delay(WinSparkConstants.DefaultDiscoveryIntervalMs, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private async Task<WindowDiscoverySnapshot> DiscoverInternalAsync(CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();
        var nativeWindows = _windowEnumerator.EnumerateVisibleWindows();
        var foregroundHandle = _windowEnumerator.GetForegroundWindowHandle();
        var processCache = new Dictionary<int, (string ProcessName, string ExecutablePath)>();
        var windows = new List<WindowInfo>(nativeWindows.Count);

        await Task.Run(() =>
        {
            foreach (var native in nativeWindows)
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (!processCache.TryGetValue(native.ProcessId, out var processInfo))
                {
                    processInfo = ResolveProcessInfo(native.ProcessId);
                    processCache[native.ProcessId] = processInfo;
                }

                if (processInfo.ProcessName.Contains("WhatsApp", StringComparison.OrdinalIgnoreCase) &&
                    WhatsAppWindowTitles.IsAuxiliary(native.Title))
                    continue;

                var metrics = _processMetrics.GetMetrics(native.ProcessId);
                var friendlyName = _nameFormatter.FormatFriendlyName(processInfo.ProcessName, native.Title, native.ProcessId);

                windows.Add(new WindowInfo
                {
                    Handle = native.Handle.ToInt64(),
                    Title = native.Title,
                    ProcessName = processInfo.ProcessName,
                    FriendlyName = friendlyName,
                    ProcessId = native.ProcessId,
                    ExecutablePath = processInfo.ExecutablePath,
                    MemoryBytes = metrics.MemoryBytes,
                    CpuPercent = metrics.CpuPercent,
                    StartTimeUtc = metrics.StartTimeUtc,
                    WindowState = native.WindowState,
                    IsActive = native.Handle == foregroundHandle
                });
            }

            _processMetrics.PruneStaleSamples(processCache.Keys.ToHashSet());
            EnsureWhatsAppWindowListed(windows, foregroundHandle, processCache);
        }, cancellationToken).ConfigureAwait(false);

        stopwatch.Stop();

        var activeWindow = windows.FirstOrDefault(w => w.IsActive);
        var snapshot = new WindowDiscoverySnapshot
        {
            Windows = windows.OrderBy(w => w.FriendlyName).ThenBy(w => w.Title).ToList(),
            ActiveWindow = activeWindow,
            CapturedAtUtc = DateTime.UtcNow,
            DiscoveryDuration = stopwatch.Elapsed
        };

        _logger.LogDebug(
            "Discovered {WindowCount} windows in {ElapsedMs}ms",
            snapshot.Windows.Count,
            snapshot.DiscoveryDuration.TotalMilliseconds);

        return snapshot;
    }

    private static void EnsureWhatsAppWindowListed(
        List<WindowInfo> windows,
        IntPtr foregroundHandle,
        Dictionary<int, (string ProcessName, string ExecutablePath)> processCache)
    {
        var handle = WhatsAppCaptureHandleResolver.FindBestWhatsAppWindow();
        if (handle <= 0)
        {
            Process? proc = null;
            try
            {
                proc = Process.GetProcessesByName("WhatsApp").FirstOrDefault()
                       ?? Process.GetProcessesByName("WhatsApp.Root").FirstOrDefault();
            }
            catch
            {
                return;
            }

            if (proc is null)
                return;

            handle = WhatsAppCaptureHandleResolver.Resolve(proc.MainWindowHandle.ToInt64());
            if (handle <= 0)
                return;
        }

        if (windows.Any(w => w.Handle == handle))
            return;

        string title;
        int processId;
        string processName;
        string executablePath;
        try
        {
            NativeMethods.GetWindowThreadProcessId(new IntPtr(handle), out var pid);
            processId = (int)pid;
            var len = NativeMethods.GetWindowTextLength(new IntPtr(handle));
            title = string.Empty;
            if (len > 0)
            {
                var sb = new System.Text.StringBuilder(len + 1);
                _ = NativeMethods.GetWindowText(new IntPtr(handle), sb, sb.Capacity);
                title = sb.ToString();
            }

            if (string.IsNullOrWhiteSpace(title) || WhatsAppWindowTitles.IsAuxiliary(title))
                title = "WhatsApp";

            if (!processCache.TryGetValue(processId, out var processInfo))
                processInfo = ResolveProcessInfo(processId);

            processName = processInfo.ProcessName;
            executablePath = processInfo.ExecutablePath;
        }
        catch
        {
            return;
        }

        windows.Add(new WindowInfo
        {
            Handle = handle,
            Title = title,
            ProcessName = processName,
            FriendlyName = "WhatsApp",
            ProcessId = processId,
            ExecutablePath = executablePath,
            IsActive = new IntPtr(handle) == foregroundHandle
        });
    }

    private static (string ProcessName, string ExecutablePath) ResolveProcessInfo(int processId)
    {
        try
        {
            using var process = Process.GetProcessById(processId);
            var processName = process.ProcessName;
            if (!processName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                processName += ".exe";

            string executablePath = string.Empty;
            try
            {
                executablePath = process.MainModule?.FileName ?? string.Empty;
            }
            catch
            {
                // Access denied for elevated/system processes.
            }

            return (processName, executablePath);
        }
        catch
        {
            return ("unknown.exe", string.Empty);
        }
    }

    public void Dispose()
    {
        _cts?.Cancel();
        _cts?.Dispose();
        _processMetrics.Dispose();
        _discoveryLock.Dispose();
    }
}
