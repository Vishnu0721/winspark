namespace WinSpark.Domain.Models.AI;

public enum WhatsAppCaptureFailureReason
{
    None,
    FocusFailure,
    BlankCapture,
    OCRFailure,
    ParserRejectedAll,
    RegionMismatch,
    WindowNotFound
}

public sealed class WhatsAppOcrLineDiagnostic
{
    public string Line { get; init; } = string.Empty;
    public bool Accepted { get; init; }
    public string RejectionReason { get; init; } = string.Empty;
}

public sealed record WhatsAppCaptureStrategyAttempt
{
    public string StrategyName { get; init; } = string.Empty;
    public long WindowHandle { get; init; }
    public long ForegroundWindowHandle { get; init; }
    public bool SetForegroundWindowResult { get; init; }
    public bool ForegroundVerified { get; init; }
    public int CaptureX { get; init; }
    public int CaptureY { get; init; }
    public int CaptureWidth { get; init; }
    public int CaptureHeight { get; init; }
    public int ImageByteCount { get; init; }
    public int OcrTextLength { get; init; }
    public int OcrLineCount { get; init; }
    public double OcrConfidence { get; init; }
    public int ParsedMessageCount { get; init; }
    public int FilteredMessageCount { get; init; }
    public bool UsedForExtraction { get; init; }
    public bool DiagnosticOnly { get; init; }
    public string? FailureNote { get; init; }
    public string? SavedImagePath { get; init; }
}

public sealed class WhatsAppCaptureRegionBounds
{
    public int WindowLeft { get; init; }
    public int WindowTop { get; init; }
    public int WindowWidth { get; init; }
    public int WindowHeight { get; init; }
    public int MessageAreaX { get; init; }
    public int MessageAreaY { get; init; }
    public int MessageAreaWidth { get; init; }
    public int MessageAreaHeight { get; init; }
    public int HeaderX { get; init; }
    public int HeaderY { get; init; }
    public int HeaderWidth { get; init; }
    public int HeaderHeight { get; init; }
    public int ComposeX { get; init; }
    public int ComposeY { get; init; }
    public int ComposeWidth { get; init; }
    public int ComposeHeight { get; init; }
}

public sealed class WhatsAppCaptureTrace
{
    public DateTime CapturedAtUtc { get; init; } = DateTime.UtcNow;
    public long WindowHandle { get; init; }
    public int ProcessId { get; init; }
    public string WindowTitle { get; init; } = string.Empty;
    public IReadOnlyList<WhatsAppCaptureStrategyAttempt> StrategyAttempts { get; init; } = [];
    public WhatsAppCaptureRegionBounds? RegionBounds { get; init; }
    public string RawOcrText { get; init; } = string.Empty;
    public IReadOnlyList<string> RawOcrFirst100Lines { get; init; } = [];
    public double OcrConfidence { get; init; }
    public IReadOnlyList<WhatsAppOcrLineDiagnostic> LineDiagnostics { get; init; } = [];
    public IReadOnlyList<string> ParsedMessages { get; init; } = [];
    public string WinningStrategy { get; init; } = string.Empty;
    public WhatsAppCaptureFailureReason FailureReason { get; init; }
    public bool IsSuccess { get; init; }
    public string? PrimarySavedImagePath { get; init; }

    public string ToDisplayText()
    {
        var lines = new List<string>
        {
            $"Capture @ {CapturedAtUtc.ToLocalTime():HH:mm:ss} | Handle={WindowHandle} PID={ProcessId}",
            $"Title: {WindowTitle}",
            $"Result: {(IsSuccess ? "SUCCESS" : $"FAILED — {FailureReason}")}",
            $"Winning strategy: {(string.IsNullOrWhiteSpace(WinningStrategy) ? "(none)" : WinningStrategy)}",
            $"Raw OCR length: {RawOcrText.Length} | Confidence: {OcrConfidence:F1}",
            $"Parsed messages: {ParsedMessages.Count}",
            string.Empty,
            "── Region Bounds (screen) ──"
        };

        if (RegionBounds is { } b)
        {
            lines.Add($"Window: ({b.WindowLeft},{b.WindowTop}) {b.WindowWidth}x{b.WindowHeight}");
            lines.Add($"Message: ({b.MessageAreaX},{b.MessageAreaY}) {b.MessageAreaWidth}x{b.MessageAreaHeight}");
            lines.Add($"Header:  ({b.HeaderX},{b.HeaderY}) {b.HeaderWidth}x{b.HeaderHeight}");
            lines.Add($"Compose: ({b.ComposeX},{b.ComposeY}) {b.ComposeWidth}x{b.ComposeHeight}");
        }

        lines.Add(string.Empty);
        lines.Add("── Strategy Attempts ──");
        foreach (var a in StrategyAttempts)
        {
            lines.Add(
                $"[{a.StrategyName}] diag={a.DiagnosticOnly} fg={a.ForegroundWindowHandle} " +
                $"setFg={a.SetForegroundWindowResult} verified={a.ForegroundVerified} " +
                $"region=({a.CaptureX},{a.CaptureY}) {a.CaptureWidth}x{a.CaptureHeight} " +
                $"bytes={a.ImageByteCount} ocrLen={a.OcrTextLength} lines={a.OcrLineCount} " +
                $"parsed={a.ParsedMessageCount} filtered={a.FilteredMessageCount}" +
                (a.FailureNote is not null ? $" NOTE: {a.FailureNote}" : "") +
                (a.SavedImagePath is not null ? $" img={a.SavedImagePath}" : ""));
        }

        if (LineDiagnostics.Count > 0)
        {
            lines.Add(string.Empty);
            lines.Add("── Line Filter Diagnostics ──");
            foreach (var d in LineDiagnostics.Take(40))
            {
                lines.Add(d.Accepted
                    ? $"  OK: \"{Truncate(d.Line, 60)}\""
                    : $"  REJECTED ({d.RejectionReason}): \"{Truncate(d.Line, 60)}\"");
            }

            if (LineDiagnostics.Count > 40)
                lines.Add($"  ... +{LineDiagnostics.Count - 40} more lines");
        }

        if (RawOcrFirst100Lines.Count > 0)
        {
            lines.Add(string.Empty);
            lines.Add("── Raw OCR (first 100 lines) ──");
            lines.AddRange(RawOcrFirst100Lines.Take(100));
        }

        return string.Join('\n', lines);
    }

    private static string Truncate(string s, int max) =>
        s.Length <= max ? s : s[..max] + "...";
}

public sealed class WhatsAppCaptureValidationResult
{
    public bool Success { get; init; }
    public WhatsAppCaptureFailureReason FailureReason { get; init; }
    public string StatusMessage { get; init; } = string.Empty;
    public WhatsAppCaptureTrace Trace { get; init; } = new();
    public IReadOnlyList<WhatsAppMessage> Messages { get; init; } = [];
    public string LatestMessage { get; init; } = string.Empty;
    public string RawOcrText { get; init; } = string.Empty;
}
