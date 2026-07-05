using WinSpark.Domain.Interfaces.Connectors;
using WinSpark.Domain.Interfaces.Vision;
using WinSpark.Infrastructure.Services.WhatsApp;

namespace WinSpark.Infrastructure.Connectors.WhatsApp;

/// <summary>Detects a sendable compose box via UIA first, OCR fallback second.</summary>
internal static class WhatsAppComposeDetector
{
    // Bare "Message" is deliberately excluded: it's a substring of real chat content
    // (message bubbles, "1 new message" toasts, "Message requests" banners) and would
    // false-positive compose-ready detection on any screen that merely shows a message.
    private static readonly string[] ComposePlaceholderHints =
    [
        "Type a message",
        "Type your message"
    ];

    public static bool HasComposeReady(long windowHandle) =>
        WhatsAppConversationStateHelper.HasVisibleComposeInput(windowHandle) ||
        WhatsAppConversationStateHelper.WaitForVisibleComposeInput(windowHandle, 1200);

    /// <summary>
    /// Fast, single-pass compose check (UIA once, then one OCR of the compose region).
    /// Use inside the conversation gate where stacked multi-second polling is not wanted.
    /// </summary>
    public static async Task<bool> HasComposeReadyFastAsync(
        long windowHandle,
        IWindowVisualCaptureService capture,
        IOcrService ocr,
        IWhatsAppVisualLayoutService layout,
        CancellationToken cancellationToken)
    {
        if (WhatsAppConversationStateHelper.HasVisibleComposeInput(windowHandle))
            return true;

        return await OcrShowsComposePlaceholderAsync(windowHandle, capture, ocr, layout, cancellationToken)
            .ConfigureAwait(false);
    }

    public static async Task<bool> HasComposeReadyAsync(
        long windowHandle,
        IWindowVisualCaptureService capture,
        IOcrService ocr,
        IWhatsAppVisualLayoutService layout,
        CancellationToken cancellationToken)
    {
        foreach (var delayMs in new[] { 0, 250, 600, 1200, 2000 })
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (delayMs > 0)
                await Task.Delay(delayMs, cancellationToken).ConfigureAwait(false);

            if (WhatsAppConversationStateHelper.HasVisibleComposeInput(windowHandle))
                return true;

            if (await OcrShowsComposePlaceholderAsync(windowHandle, capture, ocr, layout, cancellationToken)
                    .ConfigureAwait(false))
            {
                return true;
            }
        }

        return false;
    }

    private static async Task<bool> OcrShowsComposePlaceholderAsync(
        long windowHandle,
        IWindowVisualCaptureService capture,
        IOcrService ocr,
        IWhatsAppVisualLayoutService layout,
        CancellationToken cancellationToken)
    {
        if (!WhatsAppCaptureHandleResolver.TryGetScreenBounds(windowHandle, out _, out var width, out var height))
            return false;

        foreach (var regionName in new[] { "ComposeArea", "MessageArea" })
        {
            var region = layout.GetRegion(width, height, regionName);
            var bytes = await WhatsAppSidebarCaptureHelper
                .CaptureRegionBestEffortAsync(capture, windowHandle, region, cancellationToken)
                .ConfigureAwait(false);
            if (bytes.Length == 0)
                continue;

            var text = (await ocr.ExtractTextAsync(bytes, cancellationToken).ConfigureAwait(false)).Text ?? string.Empty;
            if (ComposePlaceholderHints.Any(h => text.Contains(h, StringComparison.OrdinalIgnoreCase)))
                return true;
        }

        // Full-window fallback — regional crops often miss the compose bar on WebView2.
        var full = await WhatsAppFullWindowScreenOcr.CaptureAsync(capture, ocr, windowHandle, cancellationToken)
            .ConfigureAwait(false);
        return full is not null && WhatsAppFullWindowScreenOcr.ConfirmsConversationReady(full);
    }
}
