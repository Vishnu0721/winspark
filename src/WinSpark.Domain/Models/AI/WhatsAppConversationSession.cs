using WinSpark.Domain.Models;
using WinSpark.Domain.Models.Connectors;
using WinSpark.Domain.Utilities;

namespace WinSpark.Domain.Models.AI;

public sealed class WhatsAppConversationSession
{
    public string ChatId { get; init; } = string.Empty;
    public string ChatName { get; init; } = string.Empty;
    public long WindowHandle { get; init; }
    public int ProcessId { get; init; }
    public string WindowTitle { get; init; } = string.Empty;
    public ChatFingerprint? Fingerprint { get; init; }
    public DateTime CaptureTimestampUtc { get; init; } = DateTime.UtcNow;
    public IReadOnlyList<string> LastMessages { get; init; } = [];
    public IReadOnlyList<WhatsAppMessage> ThreadMessages { get; init; } = [];
    public string LatestMessage { get; init; } = string.Empty;
    public string GeneratedReply { get; set; } = string.Empty;
    public string RawOcrText { get; init; } = string.Empty;
    public string ParsedMessagesText { get; init; } = string.Empty;
    public string ChatHeader { get; init; } = string.Empty;
    public string ComposeAreaStatus { get; init; } = string.Empty;
    public int MessageCount { get; init; }
    public string CaptureSource { get; init; } = string.Empty;
    public WhatsAppCaptureFailureReason CaptureFailureReason { get; init; }
    public string CaptureTraceText { get; init; } = string.Empty;
    public string? SavedCaptureImagePath { get; init; }
    public string? ProcessingSkipReason { get; init; }
    public string? LatestIncomingDisplayTime { get; init; }
    public string? LatestOutgoingDisplayTime { get; init; }
    public bool UsedCachedCapture { get; init; }

    public bool IsCaptured =>
        RawOcrText.Length > 0 &&
        MessageCount >= 1 &&
        !string.IsNullOrWhiteSpace(LatestMessage) &&
        !WhatsAppOcrQualityHelper.IsGarbageMessage(LatestMessage);

    public bool IsExpired(TimeSpan maxAge) =>
        DateTime.UtcNow - CaptureTimestampUtc > maxAge;

    public WindowInfo ToWindowInfo() => new()
    {
        Handle = WindowHandle,
        Title = WindowTitle,
        ProcessName = "WhatsApp",
        ProcessId = ProcessId,
        IsActive = true
    };
}

public sealed class WhatsAppPipelineSendResult
{
    public bool Sent { get; init; }
    public bool Verified { get; init; }
    public bool DraftInserted { get; init; }
    public bool EnterDelivered { get; init; }
    public bool MessageAppeared { get; init; }
    public WhatsAppSendFailureReason FailureReason { get; init; }
    public string TraceText { get; init; } = string.Empty;
    public string Status { get; init; } = string.Empty;
}

public sealed class WhatsAppPipelineStepResult
{
    public bool Success { get; init; }
    public string Message { get; init; } = string.Empty;
}

public sealed class WhatsAppE2EPipelineResult
{
    public bool CapturePass { get; init; }
    public bool ContextPass { get; init; }
    public bool ReplyPass { get; init; }
    public bool InsertPass { get; init; }
    public bool SendPass { get; init; }
    public bool VerifyPass { get; init; }
    public string GeneratedReply { get; init; } = string.Empty;
    public string LatestMessage { get; init; } = string.Empty;
    public string Status { get; init; } = string.Empty;
    public string TraceText { get; init; } = string.Empty;
    public WhatsAppPipelineSendResult? SendResult { get; init; }

    public bool AllPass => CapturePass && ContextPass && ReplyPass && InsertPass && SendPass && VerifyPass;

    public string ToStageSummary() =>
        $"Capture: {(CapturePass ? "PASS" : "FAIL")} | " +
        $"Context: {(ContextPass ? "PASS" : "FAIL")} | " +
        $"Reply: {(ReplyPass ? "PASS" : "FAIL")} | " +
        $"Insert: {(InsertPass ? "PASS" : "FAIL")} | " +
        $"Send: {(SendPass ? "PASS" : "FAIL")} | " +
        $"Verify: {(VerifyPass ? "PASS" : "FAIL")}";
}
