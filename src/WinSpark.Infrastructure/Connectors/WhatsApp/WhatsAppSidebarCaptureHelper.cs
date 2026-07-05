using System.Diagnostics;
using WinSpark.Domain.Interfaces.Connectors;
using WinSpark.Domain.Interfaces.Vision;
using WinSpark.Domain.Models.Vision;
using WinSpark.Domain.Utilities;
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
    private const int RenderSettleMs = 200;

    public static async Task<byte[]> CaptureRegionBestEffortAsync(
        IWindowVisualCaptureService capture,
        long windowHandle,
        CaptureRegion region,
        CancellationToken cancellationToken)
    {
        if (windowHandle <= 0 || region.Width <= 0 || region.Height <= 0)
            return [];

        var boundsHandle = WhatsAppCaptureHandleResolver.ResolveCaptureBoundsHandle(windowHandle);
        if (boundsHandle <= 0)
            boundsHandle = windowHandle;

        if (!WhatsAppCaptureHandleResolver.TryGetScreenBounds(boundsHandle, out var screenRect, out _, out _))
            return [];

        var screenRegion = ToScreenRegion(screenRect, region);
        return await TryScreenCaptureAsync(capture, screenRegion, cancellationToken).ConfigureAwait(false);
    }

    public static async Task<(byte[] ImageBytes, CaptureRegion ScreenRegion)> CaptureFullWindowScreenAsync(
        IWindowVisualCaptureService capture,
        long windowHandle,
        CancellationToken cancellationToken)
    {
        var boundsHandle = WhatsAppCaptureHandleResolver.ResolveCaptureBoundsHandle(windowHandle);
        if (boundsHandle <= 0)
            boundsHandle = windowHandle;

        if (!WhatsAppCaptureHandleResolver.TryGetScreenBounds(boundsHandle, out var screenRect, out var windowWidth, out var windowHeight))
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

    public static async Task<bool> EnsureWhatsAppForegroundAsync(long windowHandle, CancellationToken cancellationToken) =>
        await WhatsAppForegroundHelper.EnsureWhatsAppForegroundAsync(windowHandle, cancellationToken).ConfigureAwait(false);

    public static Task WaitForRenderAsync(CancellationToken cancellationToken) =>
        Task.Delay(RenderSettleMs, cancellationToken);

    /// <summary>
    /// Single shared check for "is the message area showing the empty welcome panel (no
    /// conversation open)?" — previously duplicated verbatim in both WhatsAppChatSwitcher and
    /// WhatsAppGroupSender, which risked the two independently drifting after a WhatsApp UI
    /// change updated only one copy.
    /// </summary>
    public static async Task<bool> IsEmptyWelcomePanelAsync(
        IWindowVisualCaptureService capture,
        IOcrService ocr,
        IWhatsAppVisualLayoutService layout,
        long windowHandle,
        CancellationToken cancellationToken)
    {
        if (!WhatsAppCaptureHandleResolver.TryGetScreenBounds(windowHandle, out _, out var windowWidth, out var windowHeight))
            return false;

        var messageRegion = layout.GetRegion(windowWidth, windowHeight, "MessageArea");
        var messageBytes = await CaptureRegionBestEffortAsync(capture, windowHandle, messageRegion, cancellationToken)
            .ConfigureAwait(false);
        if (messageBytes.Length == 0)
            return false;

        var messageOcr = await ocr.ExtractTextAsync(messageBytes, cancellationToken).ConfigureAwait(false);
        return WhatsAppOcrQualityHelper.LooksLikeEmptyConversationPanel(messageOcr.Text);
    }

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
