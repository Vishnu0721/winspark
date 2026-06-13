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
        var uiaText = TryReadComposeViaUia(windowHandle);
        var screen = await CaptureComposeScreenAsync(windowHandle, cancellationToken).ConfigureAwait(false);
        var ocrText = string.Empty;
        var imagePath = string.Empty;

        if (screen.ImageBytes.Length > 0)
        {
            var ocr = await _ocr.ExtractTextAsync(screen.ImageBytes, cancellationToken).ConfigureAwait(false);
            ocrText = ocr.Success ? ocr.Text.Trim() : string.Empty;
            imagePath = SaveComposeImage(screen.ImageBytes, windowHandle, label);
        }

        var detected = !string.IsNullOrWhiteSpace(uiaText)
            ? uiaText.Trim()
            : WhatsAppOcrQualityHelper.ExtractComposeDraftFromOcr(ocrText);

        if (string.IsNullOrWhiteSpace(detected) && !string.IsNullOrWhiteSpace(ocrText))
            detected = ocrText.Length <= 120 ? ocrText.Trim() : string.Empty;

        var method = !string.IsNullOrWhiteSpace(uiaText) ? "UIA-ValuePattern" :
            !string.IsNullOrWhiteSpace(detected) ? "ScreenOCR-ComposeTight" : "None";

        return new ComposeProbeSnapshot
        {
            DetectedText = detected,
            OcrText = ocrText,
            UiaText = uiaText ?? string.Empty,
            DetectionMethod = method,
            ComposeFound = !string.IsNullOrWhiteSpace(detected) || screen.ImageBytes.Length > 0,
            ImagePath = string.IsNullOrWhiteSpace(imagePath) ? null : imagePath
        };
    }

    private async Task<(byte[] ImageBytes, CaptureRegion Region)> CaptureComposeScreenAsync(
        long windowHandle,
        CancellationToken cancellationToken)
    {
        if (!NativeMethods.GetWindowRect(new IntPtr(windowHandle), out var rect))
            return ([], new CaptureRegion());

        var w = rect.Right - rect.Left;
        var h = rect.Bottom - rect.Top;
        if (w < 100 || h < 100)
            return ([], new CaptureRegion());

        // Tight bottom strip of chat panel only — avoids reading message history above input.
        var rel = CaptureRegion.FromRelative(w, h, 0.30, 0.91, 0.68, 0.08);
        var region = new CaptureRegion
        {
            X = rect.Left + rel.X,
            Y = rect.Top + rel.Y,
            Width = rel.Width,
            Height = rel.Height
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
        public string? ImagePath { get; init; }
    }
}

internal static class WhatsAppSendTextMatcher
{
    public static bool DraftMatches(string expected, string detected) =>
        WhatsAppOcrQualityHelper.DraftTextPresent(detected, expected);

    public static bool IsComposeEmpty(string detected, string sentDraft) =>
        WhatsAppOcrQualityHelper.IsComposeCleared(detected, sentDraft);
}

internal static class WhatsAppSendFocusHelper
{
    [DllImport("user32.dll")]
    private static extern IntPtr GetFocus();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

    public static (bool Success, bool SetForegroundResult, long ForegroundHandle) EnsureForeground(long windowHandle, int maxAttempts = 3)
    {
        var handle = new IntPtr(windowHandle);
        var lastSetFg = false;

        for (var i = 0; i < maxAttempts; i++)
        {
            if (NativeMethods.IsIconic(handle))
                WindowActionNativeMethods.ShowWindow(handle, WindowActionNativeMethods.SW_RESTORE);

            lastSetFg = WindowActionNativeMethods.SetForegroundWindow(handle);
            WindowActionNativeMethods.BringWindowToTop(handle);
            Thread.Sleep(400);

            var fg = NativeMethods.GetForegroundWindow();
            if (fg == handle)
                return (true, lastSetFg, fg.ToInt64());
        }

        return (false, lastSetFg, NativeMethods.GetForegroundWindow().ToInt64());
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
