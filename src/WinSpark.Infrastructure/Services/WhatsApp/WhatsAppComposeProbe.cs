using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Automation;
using WinSpark.Domain.Interfaces.Connectors;
using WinSpark.Domain.Interfaces.Vision;
using WinSpark.Domain.Models.Vision;
using WinSpark.Domain.Utilities;
using WinSpark.Infrastructure.Connectors.WhatsApp;
using WinSpark.Infrastructure.Native;
using WinSpark.Infrastructure.Services.WhatsApp;

namespace WinSpark.Infrastructure.Services.WhatsApp;

public sealed class WhatsAppComposeProbe
{
    private readonly IWindowVisualCaptureService _capture;
    private readonly IOcrService _ocr;
    private readonly IWhatsAppVisualLayoutService _layout;

    public WhatsAppComposeProbe(
        IWindowVisualCaptureService capture,
        IOcrService ocr,
        IWhatsAppVisualLayoutService layout)
    {
        _capture = capture;
        _ocr = ocr;
        _layout = layout;
    }

    public async Task<ComposeProbeSnapshot> ProbeAsync(long windowHandle, string label, CancellationToken cancellationToken)
    {
        var boundsHandle = WhatsAppCaptureHandleResolver.ResolveCaptureBoundsHandle(windowHandle);
        if (boundsHandle <= 0)
            boundsHandle = windowHandle;

        var uiaText = TryReadComposeViaUia(windowHandle) ?? TryReadComposeViaUia(boundsHandle);
        var screen = await CaptureComposeScreenAsync(boundsHandle, cancellationToken).ConfigureAwait(false);
        var ocrText = string.Empty;
        var imagePath = string.Empty;

        if (screen.ImageBytes.Length > 0)
        {
            var ocr = await _ocr.ExtractTextAsync(screen.ImageBytes, cancellationToken).ConfigureAwait(false);
            ocrText = ocr.Success ? ocr.Text.Trim() : string.Empty;
            imagePath = SaveComposeImage(screen.ImageBytes, boundsHandle, label);
        }

        if (WhatsAppOcrQualityHelper.IsWinSparkUiNoise(ocrText))
            ocrText = string.Empty;

        if (WhatsAppOcrQualityHelper.LooksLikeChatListClipboard(ocrText))
            ocrText = string.Empty;

        if (WhatsAppOcrQualityHelper.LooksLikeEmptyConversationPanel(ocrText))
            ocrText = string.Empty;

        if (WhatsAppOcrQualityHelper.LooksLikeMessageSelectionBar(ocrText))
            ocrText = string.Empty;

        var detected = !string.IsNullOrWhiteSpace(uiaText)
            ? uiaText.Trim()
            : WhatsAppOcrQualityHelper.ExtractComposeDraftFromOcr(ocrText);

        if (string.IsNullOrWhiteSpace(detected) && !string.IsNullOrWhiteSpace(ocrText))
            detected = ocrText.Length <= 120 ? ocrText.Trim() : string.Empty;

        if (WhatsAppOcrQualityHelper.IsWinSparkUiNoise(detected))
            detected = string.Empty;

        var cleanUiaText = WhatsAppOcrQualityHelper.IsWinSparkUiNoise(uiaText) ? string.Empty : (uiaText ?? string.Empty);
        var conversationOpen = WhatsAppConversationStateHelper.IsConversationOpen(windowHandle);

        var method = !string.IsNullOrWhiteSpace(cleanUiaText) ? "UIA-ValuePattern" :
            !string.IsNullOrWhiteSpace(detected) ? "ScreenOCR-ComposeTight" : "None";

        var hasComposeSignal = !string.IsNullOrWhiteSpace(cleanUiaText) ||
                               !string.IsNullOrWhiteSpace(detected) ||
                               WhatsAppOcrQualityHelper.HasComposePlaceholder(ocrText);
        var selectionBar = WhatsAppOcrQualityHelper.LooksLikeMessageSelectionBar(ocrText) ||
                           WhatsAppOcrQualityHelper.LooksLikeMessageSelectionBar(detected);
        var emptyPanel = WhatsAppOcrQualityHelper.LooksLikeEmptyConversationPanel(ocrText);
        var composeReady = conversationOpen &&
                           !emptyPanel &&
                           !selectionBar &&
                           (hasComposeSignal || string.IsNullOrWhiteSpace(ocrText));

        return new ComposeProbeSnapshot
        {
            DetectedText = detected,
            OcrText = ocrText,
            UiaText = cleanUiaText,
            DetectionMethod = method,
            ComposeFound = composeReady,
            HasReadableComposeTarget = composeReady,
            ImagePath = string.IsNullOrWhiteSpace(imagePath) ? null : imagePath
        };
    }

    private async Task<(byte[] ImageBytes, CaptureRegion Region)> CaptureComposeScreenAsync(
        long windowHandle,
        CancellationToken cancellationToken)
    {
        if (!WhatsAppCaptureHandleResolver.TryGetScreenBounds(windowHandle, out var screenRect, out var w, out var h))
            return ([], new CaptureRegion());

        if (w < 100 || h < 100)
            return ([], new CaptureRegion());

        var compose = _layout.GetRegion(w, h, "ComposeArea");
        var region = new CaptureRegion
        {
            X = screenRect.Left + compose.X,
            Y = screenRect.Top + compose.Y,
            Width = compose.Width,
            Height = compose.Height
        };

        var capture = await _capture.CaptureScreenRegionAsync(region, cancellationToken).ConfigureAwait(false);
        return (capture.ImageBytes, region);
    }

    private static string? TryReadComposeViaUia(long windowHandle)
    {
        try
        {
            var root = AutomationElement.FromHandle(new IntPtr(windowHandle));
            if (root is null)
                return null;

            var input = WhatsAppUiAutomation.FindComposeInput(root);
            if (input is null)
                return null;

            if (input.TryGetCurrentPattern(ValuePattern.Pattern, out var pattern) && pattern is ValuePattern value)
                return value.Current.Value;

            return input.Current.Name;
        }
        catch
        {
            return null;
        }
    }

    private static string SaveComposeImage(byte[] bytes, long windowHandle, string label)
    {
        try
        {
            var dir = Path.Combine(Path.GetTempPath(), "winspark", "send");
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, $"compose_{windowHandle}_{label}_{DateTime.UtcNow:yyyyMMdd_HHmmss_fff}.png");
            File.WriteAllBytes(path, bytes);
            return path;
        }
        catch
        {
            return string.Empty;
        }
    }

    public sealed class ComposeProbeSnapshot
    {
        public string DetectedText { get; init; } = string.Empty;
        public string OcrText { get; init; } = string.Empty;
        public string UiaText { get; init; } = string.Empty;
        public string DetectionMethod { get; init; } = string.Empty;
        public bool ComposeFound { get; init; }
        public bool HasReadableComposeTarget { get; init; }
        public string? ImagePath { get; init; }
    }
}

internal static class WhatsAppSendTextMatcher
{
    public static bool DraftMatches(string expected, string detected) =>
        WhatsAppOcrQualityHelper.DraftTextPresent(detected, expected);

    public static bool DraftMatchesRelaxed(string expected, WhatsAppComposeProbe.ComposeProbeSnapshot snap)
    {
        if (WhatsAppOcrQualityHelper.DraftTextPresent(snap.UiaText, expected))
            return true;

        if (WhatsAppOcrQualityHelper.DraftOverlapMatches(expected, snap.DetectedText, 0.55))
            return true;

        return WhatsAppOcrQualityHelper.DraftOverlapMatches(expected, snap.OcrText, 0.55);
    }

    public static bool IsComposeEmpty(string detected, string sentDraft) =>
        WhatsAppOcrQualityHelper.IsComposeCleared(detected, sentDraft);

    public static bool IsComposeProbeUnreadable(WhatsAppComposeProbe.ComposeProbeSnapshot snap) =>
        string.IsNullOrWhiteSpace(snap.DetectedText) &&
        string.IsNullOrWhiteSpace(snap.OcrText) &&
        string.IsNullOrWhiteSpace(snap.UiaText) &&
        !WhatsAppOcrQualityHelper.IsWinSparkUiNoise(snap.DetectedText) &&
        !WhatsAppOcrQualityHelper.IsWinSparkUiNoise(snap.OcrText);

    public static bool DraftVerified(string expected, WhatsAppComposeProbe.ComposeProbeSnapshot snap, string? clipboardReadBack)
    {
        if (!string.IsNullOrWhiteSpace(clipboardReadBack) && DraftMatches(expected, clipboardReadBack))
            return true;

        if (DraftMatches(expected, snap.DetectedText) ||
            DraftMatches(expected, snap.OcrText) ||
            DraftMatches(expected, snap.UiaText) ||
            DraftMatchesRelaxed(expected, snap))
        {
            return true;
        }

        return false;
    }
}

internal static class WhatsAppSendFocusHelper
{
    public static async Task<(bool Success, bool SetForegroundResult, long ForegroundHandle)> EnsureForegroundAsync(
        long windowHandle,
        CancellationToken cancellationToken,
        bool fast = false)
    {
        var captureHandle = WhatsAppCaptureHandleResolver.ResolveCaptureBoundsHandle(windowHandle);
        if (captureHandle <= 0)
            captureHandle = windowHandle;

        var focused = fast
            ? await WhatsAppForegroundHelper.EnsureWhatsAppForegroundAsync(captureHandle, cancellationToken, maxAttempts: 1, settleDelayMs: 80)
                .ConfigureAwait(false)
            : await WhatsAppForegroundHelper.EnsureWhatsAppForegroundAsync(captureHandle, cancellationToken)
                .ConfigureAwait(false);
        var fg = NativeMethods.GetForegroundWindow();
        var ready = focused && WhatsAppForegroundHelper.IsCaptureForegroundReady(captureHandle, fg);
        return (ready, focused, fg.ToInt64());
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetFocus();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

    public static (bool Success, bool SetForegroundResult, long ForegroundHandle) EnsureForeground(long windowHandle, int maxAttempts = 3)
    {
        var captureHandle = WhatsAppCaptureHandleResolver.ResolveCaptureBoundsHandle(windowHandle);
        if (captureHandle <= 0)
            captureHandle = windowHandle;

        var handle = new IntPtr(captureHandle);
        var lastSetFg = false;

        for (var i = 0; i < maxAttempts; i++)
        {
            if (NativeMethods.IsIconic(handle))
                WindowActionNativeMethods.ShowWindow(handle, WindowActionNativeMethods.SW_RESTORE);

            lastSetFg = WindowActionNativeMethods.SetForegroundWindow(handle);
            WindowActionNativeMethods.BringWindowToTop(handle);
            Thread.Sleep(400);

            var fg = NativeMethods.GetForegroundWindow();
            if (WhatsAppForegroundHelper.IsCaptureForegroundReady(captureHandle, fg))
                return (true, lastSetFg, fg.ToInt64());
        }

        var foreground = NativeMethods.GetForegroundWindow();
        return (
            WhatsAppForegroundHelper.IsCaptureForegroundReady(captureHandle, foreground),
            lastSetFg,
            foreground.ToInt64());
    }

    public static (long Handle, string ClassName) GetFocusedControlInfo()
    {
        try
        {
            var focus = GetFocus();
            if (focus == IntPtr.Zero)
                return (0, string.Empty);

            var sb = new StringBuilder(256);
            _ = GetClassName(focus, sb, sb.Capacity);
            return (focus.ToInt64(), sb.ToString());
        }
        catch
        {
            return (0, string.Empty);
        }
    }
}
