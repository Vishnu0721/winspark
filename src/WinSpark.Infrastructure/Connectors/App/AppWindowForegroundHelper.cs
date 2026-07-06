using WinSpark.Domain.Interfaces.Automation;
using WinSpark.Domain.Interfaces.Engines;
using WinSpark.Infrastructure.Connectors.Observation;
using WinSpark.Infrastructure.Native;

namespace WinSpark.Infrastructure.Connectors.App;

internal static class AppWindowForegroundHelper
{
    private static readonly TimeSpan ActivateSettleDelay = TimeSpan.FromMilliseconds(350);

    internal static long CaptureForegroundHandle()
    {
        var foreground = NativeMethods.GetForegroundWindow();
        return foreground != IntPtr.Zero ? foreground.ToInt64() : 0;
    }

    internal static long CaptureWinSparkHandle(IWindowDiscoveryEngine discoveryEngine)
    {
        var fromProcess = WinSparkObservationForegroundHelper.CaptureWinSparkHandle();
        if (fromProcess > 0)
            return fromProcess;

        var snapshot = discoveryEngine.CurrentSnapshot;
        var winSpark = snapshot?.Windows.FirstOrDefault(w =>
            w.ProcessName.Contains("winSpark", StringComparison.OrdinalIgnoreCase) ||
            w.Title.Contains("winSpark", StringComparison.OrdinalIgnoreCase));

        return winSpark?.Handle ?? 0;
    }

    internal static bool IsForegroundWindow(long windowHandle)
    {
        if (windowHandle <= 0)
            return false;

        var foreground = NativeMethods.GetForegroundWindow();
        return foreground != IntPtr.Zero && foreground.ToInt64() == windowHandle;
    }

    internal static async Task<bool> ActivateWindowAsync(
        IWindowActionService windowActions,
        long windowHandle,
        CancellationToken cancellationToken)
    {
        if (windowHandle <= 0)
            return false;

        await TryRestoreIfMinimizedAsync(windowActions, windowHandle, cancellationToken).ConfigureAwait(false);

        var result = await windowActions.ActivateAsync(windowHandle, cancellationToken).ConfigureAwait(false);
        if (!result.Success)
            result = await windowActions.BringToFrontAsync(windowHandle, cancellationToken).ConfigureAwait(false);

        if (!result.Success)
            return false;

        await Task.Delay(ActivateSettleDelay, cancellationToken).ConfigureAwait(false);
        return IsForegroundWindow(windowHandle);
    }

    private static async Task TryRestoreIfMinimizedAsync(
        IWindowActionService windowActions,
        long windowHandle,
        CancellationToken cancellationToken)
    {
        var handle = new IntPtr(windowHandle);
        if (!WindowActionNativeMethods.IsWindow(handle) || !NativeMethods.IsIconic(handle))
            return;

        await windowActions.RestoreAsync(windowHandle, cancellationToken).ConfigureAwait(false);
        await Task.Delay(ActivateSettleDelay, cancellationToken).ConfigureAwait(false);
    }

    internal static Task TryRestoreForegroundAsync(
        IWindowActionService windowActions,
        long winSparkHandle,
        long previousForegroundHandle,
        CancellationToken cancellationToken)
    {
        _ = windowActions;
        _ = cancellationToken;
        return Task.Run(() =>
            WinSparkObservationForegroundHelper.RestoreWinSparkAfterMonitor(
                winSparkHandle,
                previousForegroundHandle));
    }
}
