namespace WinSpark.Domain.Models.Connectors;

public sealed class ChatFingerprint
{
    public string ChatName { get; init; } = string.Empty;
    public string LastMessage { get; init; } = string.Empty;
    public string RecentSender { get; init; } = string.Empty;
    public string NotificationSender { get; init; } = string.Empty;
    public string ActivityState { get; init; } = string.Empty;
    public string WindowTitle { get; init; } = string.Empty;
    public DateTime CapturedAtUtc { get; init; } = DateTime.UtcNow;
    public IReadOnlyList<string> RecentMessages { get; init; } = [];

    public bool MatchesContext(ChatFingerprint other) =>
        string.IsNullOrWhiteSpace(ChatName) || string.IsNullOrWhiteSpace(other.ChatName) ||
        ChatName.Equals(other.ChatName, StringComparison.OrdinalIgnoreCase);
}

public sealed class VerificationEvidence
{
    public bool MessageVisible { get; init; }
    public bool NotificationReceived { get; init; }
    public bool CorrectChat { get; init; }
    public bool TimestampMatch { get; init; }
    public bool FingerprintMatch { get; init; }
    public bool ManualConfirmation { get; init; }
    public bool OcrMessageVisible { get; init; }
    public bool OcrChatMatch { get; init; }
    public bool OcrTimestampMatch { get; init; }
    public bool OcrContextMatch { get; init; }
    public bool SendEvidenceComplete { get; init; }
    public bool MessageAppearanceVisible { get; init; }
    public int ConfidenceScore { get; init; }
    public int Threshold { get; init; } = 70;
    public bool PassesThreshold => ConfidenceScore >= Threshold;
    public string Summary { get; init; } = string.Empty;
    public IReadOnlyDictionary<string, int> SourceScores { get; init; } = new Dictionary<string, int>();
}

public sealed class SendEvidenceResult
{
    public bool Success { get; init; }
    public bool Proven { get; init; }
    public string ExecutionId { get; init; } = string.Empty;
    public string SendMethod { get; init; } = string.Empty;
    public DateTime? SendTimestampUtc { get; init; }
    public string ChatContext { get; init; } = string.Empty;
    public string Message { get; init; } = string.Empty;
    public ChatFingerprint? Fingerprint { get; init; }
}

public sealed class MessageTrackingRecord
{
    public string TrackingId { get; init; } = string.Empty;
    public string ExecutionId { get; init; } = string.Empty;
    public string? RunId { get; init; }
    public string MessageText { get; init; } = string.Empty;
    public string ChatFingerprintJson { get; init; } = string.Empty;
    public string SendMethod { get; init; } = string.Empty;
    public DateTime? SentUtc { get; init; }
    public DateTime? VerifiedUtc { get; init; }
    public double VerificationConfidence { get; init; }
    public bool ProvenSend { get; init; }
    public bool ProvenVerify { get; init; }
}

public sealed class StrategyReliabilityScores
{
    public double KeyboardSuccessRate { get; init; }
    public double UiaSuccessRate { get; init; }
    public double OcrSuccessRate { get; init; }
    public int KeyboardSamples { get; init; }
    public int UiaSamples { get; init; }
    public int OcrSamples { get; init; }

    public string FormatLine() =>
        $"Keyboard {KeyboardSuccessRate:F0}% ({KeyboardSamples}) | UIA {UiaSuccessRate:F0}% ({UiaSamples}) | OCR {OcrSuccessRate:F0}% ({OcrSamples})";
}

public sealed class Phase96CompletionReport
{
    public bool IsComplete { get; init; }
    public int ConsecutiveRuns { get; init; }
    public CapabilityReliabilityScores Capabilities { get; init; } = new();
    public string Summary { get; init; } = string.Empty;
}
