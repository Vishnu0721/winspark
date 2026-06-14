using System.Diagnostics;
using WinSpark.Domain.Interfaces.Vision;
using WinSpark.Domain.Models.Vision;
using WinSpark.Infrastructure.Native;
using WinSpark.Infrastructure.Services.WhatsApp;

namespace WinSpark.Infrastructure.Connectors.WhatsApp;

/// <summary>
/// WhatsApp WebView2 content is blank via PrintWindow — must use screen capture after brief focus
/// (same strategy as <see cref="Services.WhatsApp.WhatsAppOcrMessageExtractor"/>).
/// </summary>
internal static class WhatsAppSidebarCaptureHelper
{
    private const int FocusMaxAttempts = 3;
    private const int FocusDelayMs = 250;
    private const int RenderSettleMs = 600;

    public static async Task<byte[]> CaptureRegionBestEffortAsync(
        IWindowVisualCaptureService capture,
        long windowHandle,
        CaptureRegion region,
        CancellationToken cancellationToken)
    {
        if (windowHandle <= 0 || region.Width <= 0 || region.Height <= 0)
            return [];

        if (!WhatsAppCaptureHandleResolver.TryGetScreenBounds(windowHandle, out var screenRect, out _, out _))
            return [];

        var screenRegion = ToScreenRegion(screenRect, region);
        return await TryScreenCaptureAsync(capture, screenRegion, cancellationToken).ConfigureAwait(false);
    }

    public static async Task<(byte[] ImageBytes, CaptureRegion ScreenRegion)> CaptureFullWindowScreenAsync(
        IWindowVisualCaptureService capture,
        long windowHandle,
        CancellationToken cancellationToken)
    {
        if (!WhatsAppCaptureHandleResolver.TryGetScreenBounds(windowHandle, out var screenRect, out var windowWidth, out var windowHeight))
            return ([], new CaptureRegion());

        var screenRegion = new CaptureRegion
        {
            X = screenRect.Left,
            Y = screenRect.Top,
            Width = windowWidth,
            Height = windowHeight
        };

        var bytes = await TryScreenCaptureAsync(capture, screenRegion, cancellationToken).ConfigureAwait(false);
        return (bytes, screenRegion);
    }

    public static CaptureRegion ToScreenRegion(NativeMethods.RECT screenRect, CaptureRegion windowRegion) =>
        new()
        {
            X = screenRect.Left + windowRegion.X,
            Y = screenRect.Top + windowRegion.Y,
            Width = windowRegion.Width,
            Height = windowRegion.Height
        };

    public static async Task<bool> EnsureWhatsAppForegroundAsync(long windowHandle, CancellationToken cancellationToken)
    {
        if (windowHandle <= 0)
            return false;

        var handle = new IntPtr(windowHandle);
        if (!WindowActionNativeMethods.IsWindow(handle))
            return false;

        NativeMethods.GetWindowThreadProcessId(handle, out var targetProcessId);
        var currentThread = WindowActionNativeMethods.GetCurrentThreadId();

        for (var attempt = 0; attempt < FocusMaxAttempts; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (NativeMethods.IsIconic(handle))
                WindowActionNativeMethods.ShowWindow(handle, WindowActionNativeMethods.SW_RESTORE);

            var foreground = NativeMethods.GetForegroundWindow();
            if (foreground != handle)
            {
                var foregroundThread = NativeMethods.GetWindowThreadProcessId(foreground, out _);
                var attached = false;
                try
                {
                    if (foregroundThread != 0 && foregroundThread != currentThread)
                        attached = WindowActionNativeMethods.AttachThreadInput(currentThread, foregroundThread, true);

                    if (targetProcessId > 0)
                        WindowActionNativeMethods.AllowSetForegroundWindow(targetProcessId);

                    WindowActionNativeMethods.AllowSetForegroundWindow((uint)Process.GetCurrentProcess().Id);
                    WindowActionNativeMethods.SetForegroundWindow(handle);
                    WindowActionNativeMethods.BringWindowToTop(handle);
                }
                finally
                {
                    if (attached)
                        WindowActionNativeMethods.AttachThreadInput(currentThread, foregroundThread, false);
                }
            }

            await Task.Delay(FocusDelayMs, cancellationToken).ConfigureAwait(false);

            if (NativeMethods.GetForegroundWindow() == handle)
                return true;
        }

        return NativeMethods.GetForegroundWindow() == handle;
    }

    public static Task WaitForRenderAsync(CancellationToken cancellationToken) =>
        Task.Delay(RenderSettleMs, cancellationToken);

    public static string SaveDiagnosticCapture(byte[] imageBytes, long windowHandle, string profileName)
    {
        if (imageBytes.Length == 0)
            return string.Empty;

        try
        {
            var dir = Path.Combine(Path.GetTempPath(), "winspark", "sidebar");
            Directory.CreateDirectory(dir);
            var fileName = $"sidebar_{windowHandle}_{profileName}_{DateTime.UtcNow:yyyyMMdd_HHmmss_fff}.png"
                .Replace(' ', '_');
            var path = Path.Combine(dir, fileName);
            File.WriteAllBytes(path, imageBytes);
            return path;
        }
        catch
        {
            return string.Empty;
        }
    }

    private static async Task<byte[]> TryScreenCaptureAsync(
        IWindowVisualCaptureService capture,
        CaptureRegion screenRegion,
        CancellationToken cancellationToken)
    {
        try
        {
            if (screenRegion.Width <= 0 || screenRegion.Height <= 0)
                return [];

            // CopyFromScreen supports multi-monitor coordinates — do not clamp to primary monitor metrics.
            var result = await capture.CaptureScreenRegionAsync(screenRegion, cancellationToken).ConfigureAwait(false);
            return result.ImageBytes;
        }
        catch
        {
            return [];
        }
    }
}

internal static class SidebarCaptureQuality
{
    public static bool HasUsableCapture(byte[] imageBytes)
    {
        if (imageBytes.Length < 512)
            return false;

        var sampleStep = Math.Max(1, imageBytes.Length / 512);
        long sum = 0;
        long sumSq = 0;
        var count = 0;

        for (var i = 0; i < imageBytes.Length; i += sampleStep)
        {
            var v = imageBytes[i];
            sum += v;
            sumSq += v * v;
            count++;
        }

        if (count <= 1)
            return false;

        var mean = sum / (double)count;
        var variance = sumSq / (double)count - mean * mean;
        return variance > 35;
    }
}
