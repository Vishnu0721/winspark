using System.Diagnostics;
using WinSpark.Domain.Interfaces.Connectors;
using WinSpark.Domain.Interfaces.Vision;
using WinSpark.Domain.Models.AI;
using WinSpark.Domain.Models.Vision;
using WinSpark.Domain.Utilities;
using OcrExtractionResult = WinSpark.Domain.Models.Vision.OcrExtractionResult;
using WinSpark.Infrastructure.Connectors.WhatsApp;
using WinSpark.Infrastructure.Native;

namespace WinSpark.Infrastructure.Services.WhatsApp;

/// <summary>
/// Screen-OCR primary WhatsApp message extraction with full capture trace diagnostics.
/// PrintWindow paths are diagnostic-only (WebView2 renders blank via PrintWindow).
/// </summary>
public sealed class WhatsAppOcrMessageExtractor
{
    private const int FocusMaxAttempts = 2;
    private const int FocusDelayMs = 100;

    private readonly IWindowVisualCaptureService _capture;
    private readonly IOcrService _ocr;
    private readonly IWhatsAppVisualLayoutService _layout;
    private readonly WhatsAppCaptureTraceStore _traceStore;

    public WhatsAppOcrMessageExtractor(
        IWindowVisualCaptureService capture,
        IOcrService ocr,
        IWhatsAppVisualLayoutService layout,
        WhatsAppCaptureTraceStore traceStore)
    {
        _capture = capture;
        _ocr = ocr;
        _layout = layout;
        _traceStore = traceStore;
    }

    public WhatsAppCaptureTrace? LastTrace => _traceStore.LastTrace;

    private const int WebViewRenderDelayMs = 250;
    private const int WebViewRenderDelayWhenForegroundMs = 80;

    public async Task<WhatsAppOcrExtractionResult> ExtractAsync(
        long windowHandle,
        CancellationToken cancellationToken = default,
        bool waitForWebViewRender = true,
        bool requireForegroundFocus = true)
    {
        var result = await CaptureCoreAsync(
            windowHandle,
            validationOnly: false,
            cancellationToken,
            waitForWebViewRender,
            requireForegroundFocus).ConfigureAwait(false);
        return new WhatsAppOcrExtractionResult
        {
            Messages = result.Messages,
            RawOcrText = result.RawOcrText,
            Source = result.WinningStrategy,
            Trace = result.Trace,
            LastOcr = result.LastOcr,
            FailureReason = result.FailureReason
        };
    }

    public async Task<WhatsAppCaptureValidationResult> ValidateCaptureAsync(
        long windowHandle,
        CancellationToken cancellationToken = default)
    {
        var result = await CaptureCoreAsync(
            windowHandle,
            validationOnly: true,
            cancellationToken,
            waitForWebViewRender: true,
            requireForegroundFocus: true).ConfigureAwait(false);
        return new WhatsAppCaptureValidationResult
        {
            Success = result.IsSuccess,
            FailureReason = result.FailureReason,
            StatusMessage = result.IsSuccess
                ? $"Captured {result.Messages.Count} messages via {result.WinningStrategy}"
                : $"Capture failed — {result.FailureReason}",
            Trace = result.Trace,
            Messages = result.Messages,
            LatestMessage = result.Messages.LastOrDefault(m => m.Sender == MessageSender.Contact)?.Text
                            ?? result.Messages.LastOrDefault()?.Text
                            ?? string.Empty,
            RawOcrText = result.RawOcrText
        };
    }

    public Task<WhatsAppOcrExtractionResult> ExtractFromProcessAsync(
        string? chatId,
        CancellationToken cancellationToken = default)
    {
        _ = chatId;
        var handle = WhatsAppCaptureHandleResolver.GetMainWindowHandle();
        if (handle <= 0)
            handle = WhatsAppCaptureHandleResolver.FindBestWhatsAppWindow();
        if (handle <= 0)
        {
            var failTrace = BuildFailedTrace(0, 0, "WhatsApp", WhatsAppCaptureFailureReason.WindowNotFound, []);
            _traceStore.Set(failTrace);
            return Task.FromResult(new WhatsAppOcrExtractionResult
            {
                Source = "WindowNotFound",
                FailureReason = WhatsAppCaptureFailureReason.WindowNotFound,
                Trace = failTrace
            });
        }

        return ExtractAsync(handle, cancellationToken);
    }

    private async Task<CaptureCoreResult> CaptureCoreAsync(
        long windowHandle,
        bool validationOnly,
        CancellationToken cancellationToken,
        bool waitForWebViewRender = true,
        bool requireForegroundFocus = true)
    {
        var previousForeground = WhatsAppForegroundHelper.CaptureForegroundHandle();
        try
        {
            return await CaptureCoreInnerAsync(
                windowHandle,
                validationOnly,
                cancellationToken,
                waitForWebViewRender,
                requireForegroundFocus).ConfigureAwait(false);
        }
        finally
        {
            if (requireForegroundFocus)
                WhatsAppForegroundHelper.TryRestoreForeground(previousForeground);
        }
    }

    private async Task<CaptureCoreResult> CaptureCoreInnerAsync(
        long windowHandle,
        bool validationOnly,
        CancellationToken cancellationToken,
        bool waitForWebViewRender = true,
        bool requireForegroundFocus = true)
    {
        var attempts = new List<WhatsAppCaptureStrategyAttempt>();

        var observationHandle = WhatsAppCaptureHandleResolver.Resolve(windowHandle);
        if (observationHandle <= 0)
        {
            var failedTrace = BuildFailedTrace(windowHandle, 0, string.Empty, WhatsAppCaptureFailureReason.WindowNotFound, attempts);
            _traceStore.Set(failedTrace);
            return CaptureCoreResult.Fail(failedTrace, WhatsAppCaptureFailureReason.WindowNotFound);
        }

        var captureBoundsHandle = WhatsAppCaptureHandleResolver.ResolveCaptureBoundsHandle(observationHandle);
        if (captureBoundsHandle <= 0)
            captureBoundsHandle = observationHandle;

        var handle = new IntPtr(captureBoundsHandle);
        if (!WindowActionNativeMethods.IsWindow(handle))
        {
            var failedTrace = BuildFailedTrace(captureBoundsHandle, 0, string.Empty, WhatsAppCaptureFailureReason.WindowNotFound, attempts);
            _traceStore.Set(failedTrace);
            return CaptureCoreResult.Fail(failedTrace, WhatsAppCaptureFailureReason.WindowNotFound);
        }

        var processId = TryGetProcessId(captureBoundsHandle);
        var windowTitle = TryGetWindowTitle(handle);

        if (!WhatsAppCaptureHandleResolver.TryGetScreenBounds(captureBoundsHandle, out var screenRect, out var windowWidth, out var windowHeight))
        {
            var failedTrace = BuildFailedTrace(windowHandle, processId, windowTitle, WhatsAppCaptureFailureReason.RegionMismatch, attempts);
            _traceStore.Set(failedTrace);
            return CaptureCoreResult.Fail(failedTrace, WhatsAppCaptureFailureReason.RegionMismatch);
        }

        var regionBounds = BuildRegionBounds(screenRect, windowWidth, windowHeight);

        var focusOk = true;
        var setFgResult = false;
        var fgHandle = 0L;

        if (requireForegroundFocus)
        {
            (focusOk, setFgResult, fgHandle) = await EnsureForegroundVerifiedAsync(captureBoundsHandle, cancellationToken).ConfigureAwait(false);
            if (focusOk)
                WhatsAppKeyboardAutomation.ScrollChatToBottom(captureBoundsHandle);

            if (!focusOk)
            {
                attempts.Add(new WhatsAppCaptureStrategyAttempt
                {
                    StrategyName = "ForegroundValidation",
                    WindowHandle = windowHandle,
                    ForegroundWindowHandle = fgHandle,
                    SetForegroundWindowResult = setFgResult,
                    ForegroundVerified = false,
                    FailureNote = "GetForegroundWindow() != WhatsApp handle after retries",
                    DiagnosticOnly = true
                });

                var focusTrace = BuildTrace(
                    captureBoundsHandle, processId, windowTitle, attempts, regionBounds,
                    rawOcr: string.Empty, confidence: 0, lineDiagnostics: [],
                    parsed: [], winning: string.Empty,
                    WhatsAppCaptureFailureReason.FocusFailure, null);
                _traceStore.Set(focusTrace);
                return CaptureCoreResult.Fail(focusTrace, WhatsAppCaptureFailureReason.FocusFailure);
            }
        }

        if (waitForWebViewRender)
        {
            var renderDelay = focusOk && WhatsAppForegroundHelper.IsCaptureForegroundReady(
                captureBoundsHandle,
                new IntPtr(fgHandle))
                ? WebViewRenderDelayWhenForegroundMs
                : WebViewRenderDelayMs;
            await Task.Delay(renderDelay, cancellationToken).ConfigureAwait(false);
        }

        string bestRaw = string.Empty;
        string bestStrategy = string.Empty;
        double bestConfidence = 0;
        List<WhatsAppMessage> bestMessages = [];
        List<WhatsAppOcrLineDiagnostic> bestLineDiagnostics = [];
        string? primaryImagePath = null;
        OcrExtractionResult? lastOcr = null;
        OcrExtractionResult? bestOcr = null;
        int bestRegionWidth = 0;

        // PRIMARY: screen capture — try default layout then wider fallbacks for sidebar-hidden / DPI layouts.
        foreach (var profile in BuildMessageRegionProfiles(windowWidth, windowHeight, regionBounds))
        {
            var screenResult = await RunScreenMessageCaptureAsync(
                captureBoundsHandle, fgHandle, setFgResult, profile.Bounds, profile.Name, cancellationToken).ConfigureAwait(false);

            if (screenResult.Attempt.ImageByteCount == 0 || string.IsNullOrWhiteSpace(screenResult.OcrText))
            {
                attempts.Add(screenResult.Attempt);
                continue;
            }

            lastOcr = screenResult.Ocr;
            var messages = ResolveMessages(screenResult.Ocr, screenResult.OcrText, profile.Bounds.MessageAreaWidth);
            var diag = WhatsAppOcrFilterDiagnostics.ParseWithDiagnostics(screenResult.OcrText);

            var screenAttempt = screenResult.Attempt with
            {
                OcrTextLength = screenResult.OcrText.Length,
                OcrLineCount = Math.Max(diag.First100Lines.Count, messages.Count),
                OcrConfidence = screenResult.Confidence,
                ParsedMessageCount = messages.Count,
                FilteredMessageCount = messages.Count,
                UsedForExtraction = messages.Count > 0
            };
            attempts.Add(screenAttempt);

            if (string.IsNullOrWhiteSpace(bestRaw))
            {
                bestRaw = screenResult.OcrText;
                bestLineDiagnostics = diag.LineDiagnostics;
            }

            if (messages.Count > bestMessages.Count)
            {
                bestMessages = messages;
                bestRaw = screenResult.OcrText;
                bestStrategy = profile.Name;
                bestConfidence = screenResult.Confidence;
                bestLineDiagnostics = diag.LineDiagnostics;
                primaryImagePath = screenAttempt.SavedImagePath;
                regionBounds = profile.Bounds;
                bestOcr = screenResult.Ocr;
                bestRegionWidth = profile.Bounds.MessageAreaWidth;
            }

            if (bestMessages.Count > 0)
                break;
        }

        if (bestMessages.Count == 0 && lastOcr is not null)
        {
            var fallbackWidth = bestRegionWidth > 0 ? bestRegionWidth : regionBounds.MessageAreaWidth;
            bestMessages = WhatsAppOcrTextNormalizer.ExtractMessagesFromOcr(lastOcr, fallbackWidth);
            if (bestMessages.Count > 0)
                bestStrategy = string.IsNullOrWhiteSpace(bestStrategy) ? "OCR-Normalized" : $"{bestStrategy}+Normalized";
        }

        if (bestMessages.Count == 0 && !string.IsNullOrWhiteSpace(bestRaw))
        {
            var relaxed = WhatsAppOcrFilterDiagnostics.ExtractRelaxedMessages(bestRaw);
            if (relaxed.Count > 0)
            {
                bestMessages = relaxed;
                bestStrategy = string.IsNullOrWhiteSpace(bestStrategy) ? "OCR-Relaxed" : $"{bestStrategy}+Relaxed";
            }
        }

        // DIAGNOSTIC ONLY: PrintWindow captures run full-window screen capture + full-window OCR
        // (the single most expensive step) and are never used for extraction. Run them only for the
        // Validate Capture path; skip on the hot Analyze path to keep capture fast.
        if (validationOnly)
        {
            var printMsg = await RunPrintWindowDiagnosticAsync(
                captureBoundsHandle, fgHandle, setFgResult, WindowCaptureArea.MessageArea, "DIAG-PrintWindow-MessageArea",
                regionBounds, cancellationToken).ConfigureAwait(false);
            attempts.Add(printMsg);

            var printFull = await RunPrintWindowDiagnosticAsync(
                captureBoundsHandle, fgHandle, setFgResult, WindowCaptureArea.FullWindow, "DIAG-PrintWindow-FullWindow",
                regionBounds, cancellationToken).ConfigureAwait(false);
            attempts.Add(printFull);
        }

        var imageBytes = attempts
            .Where(a => !a.DiagnosticOnly && a.ImageByteCount > 0)
            .Select(a => a.ImageByteCount)
            .DefaultIfEmpty(0)
            .Max();
        var failureReason = ResolveFailureReason(bestRaw, bestMessages, imageBytes);
        var isSuccess = bestRaw.Length > 0 && bestMessages.Count >= 1;

        if (isSuccess && WhatsAppOcrQualityHelper.LooksLikeWinSparkPanelOcr(bestRaw))
        {
            bestMessages = [];
            bestRaw = string.Empty;
            failureReason = WhatsAppCaptureFailureReason.BlankCapture;
            isSuccess = false;
        }

        var trace = BuildTrace(
            captureBoundsHandle, processId, windowTitle, attempts, regionBounds,
            bestRaw, bestConfidence, bestLineDiagnostics,
            bestMessages.Select(m => m.Text).ToList(),
            bestStrategy,
            isSuccess ? WhatsAppCaptureFailureReason.None : failureReason,
            primaryImagePath);

        _traceStore.Set(trace);

        if (!isSuccess)
            return CaptureCoreResult.Fail(trace, failureReason);

        return new CaptureCoreResult
        {
            IsSuccess = true,
            FailureReason = WhatsAppCaptureFailureReason.None,
            Messages = bestMessages,
            RawOcrText = bestRaw,
            WinningStrategy = bestStrategy,
            Trace = trace,
            LastOcr = bestOcr ?? lastOcr,
            MessageAreaWidth = bestRegionWidth > 0 ? bestRegionWidth : regionBounds.MessageAreaWidth
        };
    }

    private async Task<(bool Ok, bool SetForegroundResult, long ForegroundHandle)> EnsureForegroundVerifiedAsync(
        long windowHandle,
        CancellationToken cancellationToken)
    {
        var lastSetFg = false;

        for (var attempt = 0; attempt < FocusMaxAttempts; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var handle = new IntPtr(windowHandle);
            if (NativeMethods.IsIconic(handle))
                WindowActionNativeMethods.ShowWindow(handle, WindowActionNativeMethods.SW_RESTORE);

            lastSetFg = WindowActionNativeMethods.SetForegroundWindow(handle);
            WindowActionNativeMethods.BringWindowToTop(handle);
            await Task.Delay(FocusDelayMs, cancellationToken).ConfigureAwait(false);

            var fg = NativeMethods.GetForegroundWindow();
            if (WhatsAppForegroundHelper.IsCaptureForegroundReady(windowHandle, fg))
                return (true, lastSetFg, fg.ToInt64());
        }

        var focused = await WhatsAppForegroundHelper.EnsureWhatsAppForegroundAsync(windowHandle, cancellationToken)
            .ConfigureAwait(false);
        var foregroundHandle = NativeMethods.GetForegroundWindow().ToInt64();
        var ready = focused && WhatsAppForegroundHelper.IsCaptureForegroundReady(
            windowHandle,
            NativeMethods.GetForegroundWindow());
        return (ready, lastSetFg, foregroundHandle);
    }

    private async Task<ScreenCaptureRunResult> RunScreenMessageCaptureAsync(
        long windowHandle,
        long fgHandle,
        bool setFgResult,
        WhatsAppCaptureRegionBounds bounds,
        string strategyName,
        CancellationToken cancellationToken)
    {
        var region = new CaptureRegion
        {
            X = bounds.MessageAreaX,
            Y = bounds.MessageAreaY,
            Width = bounds.MessageAreaWidth,
            Height = bounds.MessageAreaHeight
        };

        var capture = await _capture.CaptureScreenRegionAsync(region, cancellationToken).ConfigureAwait(false);
        var attempt = new WhatsAppCaptureStrategyAttempt
        {
            StrategyName = strategyName,
            WindowHandle = windowHandle,
            ForegroundWindowHandle = fgHandle,
            SetForegroundWindowResult = setFgResult,
            ForegroundVerified = true,
            CaptureX = region.X,
            CaptureY = region.Y,
            CaptureWidth = region.Width,
            CaptureHeight = region.Height,
            ImageByteCount = capture.ImageBytes.Length,
            DiagnosticOnly = false
        };

        if (capture.ImageBytes.Length == 0)
        {
            attempt = attempt with { FailureNote = "BlankCapture — zero image bytes" };
            return new ScreenCaptureRunResult { Attempt = attempt, OcrText = string.Empty, Confidence = 0 };
        }

        var ocr = await _ocr.ExtractTextAsync(capture.ImageBytes, cancellationToken).ConfigureAwait(false);
        var text = ocr.Success ? WhatsAppOcrTextNormalizer.Normalize(ocr) : string.Empty;

        var savedPath = WhatsAppCaptureImageAnnotator.SaveAnnotatedCapture(
            capture.ImageBytes, bounds, strategyName, windowHandle);

        attempt = attempt with { SavedImagePath = string.IsNullOrWhiteSpace(savedPath) ? null : savedPath };

        if (string.IsNullOrWhiteSpace(text))
            attempt = attempt with { FailureNote = "OCRFailure — no text recognized" };

        return new ScreenCaptureRunResult
        {
            Attempt = attempt,
            OcrText = text,
            Confidence = ocr.Confidence,
            Ocr = ocr
        };
    }

    private async Task<WhatsAppCaptureStrategyAttempt> RunPrintWindowDiagnosticAsync(
        long windowHandle,
        long fgHandle,
        bool setFgResult,
        WindowCaptureArea area,
        string strategyName,
        WhatsAppCaptureRegionBounds bounds,
        CancellationToken cancellationToken)
    {
        var capture = await _capture.CaptureAreaAsync(windowHandle, area, cancellationToken).ConfigureAwait(false);
        var ocr = capture.ImageBytes.Length > 0
            ? await _ocr.ExtractTextAsync(capture.ImageBytes, cancellationToken).ConfigureAwait(false)
            : new OcrExtractionResult { Success = false };

        var savedPath = WhatsAppCaptureImageAnnotator.SaveFullWindowDiagnostic(
            capture.ImageBytes, bounds, strategyName, windowHandle);

        return new WhatsAppCaptureStrategyAttempt
        {
            StrategyName = strategyName,
            WindowHandle = windowHandle,
            ForegroundWindowHandle = fgHandle,
            SetForegroundWindowResult = setFgResult,
            ForegroundVerified = true,
            CaptureWidth = capture.Metadata.WindowWidth,
            CaptureHeight = capture.Metadata.WindowHeight,
            ImageByteCount = capture.ImageBytes.Length,
            OcrTextLength = ocr.Text?.Length ?? 0,
            OcrLineCount = string.IsNullOrWhiteSpace(ocr.Text) ? 0 : ocr.Text.Split('\n').Length,
            OcrConfidence = ocr.Confidence,
            DiagnosticOnly = true,
            UsedForExtraction = false,
            FailureNote = capture.ImageBytes.Length == 0 ? "PrintWindow blank (WebView2)" : null,
            SavedImagePath = string.IsNullOrWhiteSpace(savedPath) ? null : savedPath
        };
    }

    private static WhatsAppCaptureFailureReason ResolveFailureReason(string raw, List<WhatsAppMessage> messages, int imageBytes)
    {
        if (imageBytes == 0)
            return WhatsAppCaptureFailureReason.BlankCapture;

        if (string.IsNullOrWhiteSpace(raw))
            return WhatsAppCaptureFailureReason.OCRFailure;

        if (messages.Count == 0)
            return WhatsAppCaptureFailureReason.ParserRejectedAll;

        return WhatsAppCaptureFailureReason.None;
    }

    private WhatsAppCaptureRegionBounds BuildRegionBounds(
        NativeMethods.RECT screenRect,
        int windowWidth,
        int windowHeight,
        CaptureRegion? messageOverride = null)
    {
        var msg = messageOverride ?? _layout.GetRegion(windowWidth, windowHeight, "MessageArea");
        var header = _layout.GetRegion(windowWidth, windowHeight, "ChatHeader");
        var compose = _layout.GetRegion(windowWidth, windowHeight, "ComposeArea");

        return new WhatsAppCaptureRegionBounds
        {
            WindowLeft = screenRect.Left,
            WindowTop = screenRect.Top,
            WindowWidth = windowWidth,
            WindowHeight = windowHeight,
            MessageAreaX = screenRect.Left + msg.X,
            MessageAreaY = Math.Max(0, screenRect.Top + msg.Y),
            MessageAreaWidth = msg.Width,
            MessageAreaHeight = msg.Height,
            HeaderX = screenRect.Left + header.X,
            HeaderY = Math.Max(0, screenRect.Top + header.Y),
            HeaderWidth = header.Width,
            HeaderHeight = header.Height,
            ComposeX = screenRect.Left + compose.X,
            ComposeY = screenRect.Top + compose.Y,
            ComposeWidth = compose.Width,
            ComposeHeight = compose.Height
        };
    }

    private IEnumerable<(string Name, WhatsAppCaptureRegionBounds Bounds)> BuildMessageRegionProfiles(
        int windowWidth,
        int windowHeight,
        WhatsAppCaptureRegionBounds defaultBounds)
    {
        yield return ("OCR-ScreenChat", defaultBounds);

        var wideMsg = CaptureRegion.FromRelative(windowWidth, windowHeight, 0.18, 0.08, 0.82, 0.84);
        yield return ("OCR-ScreenChat-Wide", BuildRegionBounds(
            new NativeMethods.RECT
            {
                Left = defaultBounds.WindowLeft,
                Top = defaultBounds.WindowTop,
                Right = defaultBounds.WindowLeft + windowWidth,
                Bottom = defaultBounds.WindowTop + windowHeight
            },
            windowWidth,
            windowHeight,
            wideMsg));

        var fullMsg = CaptureRegion.FromRelative(windowWidth, windowHeight, 0.0, 0.10, 1.0, 0.80);
        yield return ("OCR-ScreenChat-Full", BuildRegionBounds(
            new NativeMethods.RECT
            {
                Left = defaultBounds.WindowLeft,
                Top = defaultBounds.WindowTop,
                Right = defaultBounds.WindowLeft + windowWidth,
                Bottom = defaultBounds.WindowTop + windowHeight
            },
            windowWidth,
            windowHeight,
            fullMsg));

        var fullWindowMsg = CaptureRegion.FromRelative(windowWidth, windowHeight, 0.0, 0.0, 1.0, 0.88);
        yield return ("OCR-ScreenFullWindow", BuildRegionBounds(
            new NativeMethods.RECT
            {
                Left = defaultBounds.WindowLeft,
                Top = defaultBounds.WindowTop,
                Right = defaultBounds.WindowLeft + windowWidth,
                Bottom = defaultBounds.WindowTop + windowHeight
            },
            windowWidth,
            windowHeight,
            fullWindowMsg));
    }

    private static WhatsAppCaptureTrace BuildTrace(
        long windowHandle,
        int processId,
        string windowTitle,
        List<WhatsAppCaptureStrategyAttempt> attempts,
        WhatsAppCaptureRegionBounds regionBounds,
        string rawOcr,
        double confidence,
        List<WhatsAppOcrLineDiagnostic> lineDiagnostics,
        List<string> parsed,
        string winning,
        WhatsAppCaptureFailureReason failure,
        string? primaryImagePath)
    {
        var first100 = rawOcr
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(l => l.Trim())
            .Where(l => l.Length > 0)
            .Take(100)
            .ToList();

        var isSuccess = rawOcr.Length > 0 && parsed.Count >= 1;

        return new WhatsAppCaptureTrace
        {
            WindowHandle = windowHandle,
            ProcessId = processId,
            WindowTitle = windowTitle,
            StrategyAttempts = attempts,
            RegionBounds = regionBounds,
            RawOcrText = rawOcr,
            RawOcrFirst100Lines = first100,
            OcrConfidence = confidence,
            LineDiagnostics = lineDiagnostics,
            ParsedMessages = parsed,
            WinningStrategy = winning,
            FailureReason = isSuccess ? WhatsAppCaptureFailureReason.None : failure,
            IsSuccess = isSuccess,
            PrimarySavedImagePath = primaryImagePath
        };
    }

    private static WhatsAppCaptureTrace BuildFailedTrace(
        long windowHandle,
        int processId,
        string windowTitle,
        WhatsAppCaptureFailureReason reason,
        List<WhatsAppCaptureStrategyAttempt> attempts) =>
        new()
        {
            WindowHandle = windowHandle,
            ProcessId = processId,
            WindowTitle = windowTitle,
            StrategyAttempts = attempts,
            FailureReason = reason,
            IsSuccess = false
        };

    private static int TryGetProcessId(long windowHandle)
    {
        try
        {
            NativeMethods.GetWindowThreadProcessId(new IntPtr(windowHandle), out var pid);
            return (int)pid;
        }
        catch
        {
            return 0;
        }
    }

    private static string TryGetWindowTitle(IntPtr handle)
    {
        try
        {
            var len = NativeMethods.GetWindowTextLength(handle);
            if (len <= 0) return string.Empty;
            var sb = new System.Text.StringBuilder(len + 1);
            _ = NativeMethods.GetWindowText(handle, sb, sb.Capacity);
            return sb.ToString();
        }
        catch
        {
            return string.Empty;
        }
    }

    private static List<WhatsAppMessage> ResolveMessages(
        OcrExtractionResult? ocr,
        string normalizedText,
        int messageAreaWidth = 0)
    {
        if (ocr is not null)
        {
            var fromOcr = WhatsAppOcrTextNormalizer.ExtractMessagesFromOcr(ocr, messageAreaWidth);
            if (fromOcr.Count > 0)
                return fromOcr;
        }

        return WhatsAppOcrFilterDiagnostics.ParseWithDiagnostics(normalizedText).Messages;
    }

    private sealed class ScreenCaptureRunResult
    {
        public required WhatsAppCaptureStrategyAttempt Attempt { get; init; }
        public required string OcrText { get; init; }
        public required double Confidence { get; init; }
        public OcrExtractionResult? Ocr { get; init; }
    }

    private sealed class CaptureCoreResult
    {
        public bool IsSuccess { get; init; }
        public WhatsAppCaptureFailureReason FailureReason { get; init; }
        public List<WhatsAppMessage> Messages { get; init; } = [];
        public string RawOcrText { get; init; } = string.Empty;
        public string WinningStrategy { get; init; } = string.Empty;
        public WhatsAppCaptureTrace Trace { get; init; } = new();
        public OcrExtractionResult? LastOcr { get; init; }
        public int MessageAreaWidth { get; init; }

        public static CaptureCoreResult Fail(WhatsAppCaptureTrace trace, WhatsAppCaptureFailureReason reason) =>
            new() { IsSuccess = false, FailureReason = reason, Trace = trace };
    }
}
