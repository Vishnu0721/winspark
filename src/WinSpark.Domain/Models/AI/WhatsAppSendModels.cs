namespace WinSpark.Domain.Models.AI;

public enum WhatsAppSendFailureReason
{
    None,
    WindowNotFocused,
    ComposeNotFound,
    DraftNotInserted,
    DraftMismatch,
    EnterIgnored,
    MessageNotAppeared,
    VerificationFailed,
    NoSession,
    InvalidWindow,
    EmptyText
}

public sealed class WhatsAppSendTrace
{
    public DateTime StartedAtUtc { get; init; } = DateTime.UtcNow;
    public string ChatId { get; init; } = string.Empty;
    public long WindowHandle { get; init; }
    public int ProcessId { get; init; }
    public int MessageLength { get; init; }
    public bool FocusAttempted { get; init; }
    public bool SetForegroundWindowResult { get; init; }
    public long ForegroundWindowHandle { get; init; }
    public bool FocusSuccess { get; init; }
    public bool ComposeDetected { get; init; }
    public string ComposeDetectionMethod { get; init; } = string.Empty;
    public string? ComposeBeforeImagePath { get; init; }
    public string ComposeBeforeOcr { get; init; } = string.Empty;
    public string InjectionStrategy { get; init; } = string.Empty;
    public bool InjectionAttempted { get; init; }
    public bool InjectionSuccess { get; init; }
    public string ExpectedDraft { get; init; } = string.Empty;
    public string DetectedComposeAfterInsert { get; init; } = string.Empty;
    public bool InsertionMatch { get; init; }
    public string? ComposeAfterInsertImagePath { get; init; }
    public string KeyboardStrategy { get; init; } = string.Empty;
    public string SendStrategyUsed { get; init; } = string.Empty;
    public DateTime? SendStrategyAtUtc { get; init; }
    public long FocusedControlHandle { get; init; }
    public string FocusedControlClass { get; init; } = string.Empty;
    public bool EnterKeyDownSent { get; init; }
    public bool EnterKeyUpSent { get; init; }
    public DateTime? EnterSentAtUtc { get; init; }
    public string ComposeAfterEnter { get; init; } = string.Empty;
    public bool ComposeEmptyAfterEnter { get; init; }
    public string? ComposeAfterEnterImagePath { get; init; }
    public bool MessageAppeared { get; init; }
    public bool VerificationAttempted { get; init; }
    public bool VerificationSuccess { get; init; }
    public string VerificationDetail { get; init; } = string.Empty;
    public WhatsAppSendFailureReason FailureReason { get; init; }
    public bool IsSuccess { get; init; }

    public string ToDisplayText()
    {
        var lines = new List<string>
        {
            $"Send trace @ {StartedAtUtc.ToLocalTime():HH:mm:ss}",
            $"Chat: {ChatId} | Handle={WindowHandle} | PID={ProcessId} | MsgLen={MessageLength}",
            $"Focus: attempted={FocusAttempted} setFg={SetForegroundWindowResult} fgHandle={ForegroundWindowHandle} success={FocusSuccess}",
            $"Compose: detected={ComposeDetected} method={ComposeDetectionMethod}",
            $"  before OCR: \"{Truncate(ComposeBeforeOcr, 80)}\"",
            ComposeBeforeImagePath is not null ? $"  before img: {ComposeBeforeImagePath}" : "  before img: (none)",
            $"Injection: strategy={InjectionStrategy} attempted={InjectionAttempted} success={InjectionSuccess}",
            $"  expected: \"{Truncate(ExpectedDraft, 80)}\"",
            $"  detected after insert: \"{Truncate(DetectedComposeAfterInsert, 80)}\"",
            $"  insertion match: {InsertionMatch}",
            ComposeAfterInsertImagePath is not null ? $"  after-insert img: {ComposeAfterInsertImagePath}" : "",
            $"Send: strategy={SendStrategyUsed} at={SendStrategyAtUtc?.ToLocalTime():HH:mm:ss.fff}",
            $"Enter: strategy={KeyboardStrategy} focused={FocusedControlHandle} class={FocusedControlClass}",
            $"  KeyDown={EnterKeyDownSent} KeyUp={EnterKeyUpSent} at={EnterSentAtUtc?.ToLocalTime():HH:mm:ss.fff}",
            $"  compose after enter: \"{Truncate(ComposeAfterEnter, 80)}\" empty={ComposeEmptyAfterEnter}",
            ComposeAfterEnterImagePath is not null ? $"  after-enter img: {ComposeAfterEnterImagePath}" : "",
            $"Post-send: messageAppeared={MessageAppeared} verifyAttempted={VerificationAttempted} verifyOk={VerificationSuccess}",
            $"  verify: {VerificationDetail}",
            $"Result: {(IsSuccess ? "SUCCESS" : $"FAILED — {FailureReason}")}"
        };

        return string.Join('\n', lines.Where(l => l.Length > 0));
    }

    private static string Truncate(string s, int max) =>
        s.Length <= max ? s : s[..max] + "...";
}

public sealed class WhatsAppSendPipelineResult
{
    public bool Sent { get; init; }
    public bool Verified { get; init; }
    public bool DraftInserted { get; init; }
    public bool EnterDelivered { get; init; }
    public bool MessageAppeared { get; init; }
    public WhatsAppSendFailureReason FailureReason { get; init; }
    public string Status { get; init; } = string.Empty;
    public WhatsAppSendTrace Trace { get; init; } = new();

    public bool IsSuccess => FailureReason == WhatsAppSendFailureReason.None && EnterDelivered;
}

public sealed class WhatsAppSendValidationResult
{
    public bool Success { get; init; }
    public WhatsAppSendFailureReason FailureReason { get; init; }
    public string StatusMessage { get; init; } = string.Empty;
    public WhatsAppSendTrace Trace { get; init; } = new();
}
