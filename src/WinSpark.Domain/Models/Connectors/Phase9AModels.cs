namespace WinSpark.Domain.Models.Connectors;

public sealed class WhatsAppConversationContext
{
    public string ChatName { get; init; } = string.Empty;
    public string LatestMessage { get; init; } = string.Empty;
    public IReadOnlyList<string> VisibleMessages { get; init; } = [];
    public IReadOnlyList<string> Timestamps { get; init; } = [];
    public IReadOnlyList<string> SenderNames { get; init; } = [];
    public double Confidence { get; init; }
    public string Source { get; init; } = "OCR";
    public string RawOcrText { get; init; } = string.Empty;
}

public sealed class OcrVerificationSignals
{
    public bool OcrMessageVisible { get; init; }
    public bool OcrChatMatch { get; init; }
    public bool OcrTimestampMatch { get; init; }
    public bool OcrContextMatch { get; init; }
    public bool MessageAppearanceVisible { get; init; }
    public double OcrConfidence { get; init; }
    public double RegionConfidence { get; init; }
    public double MessageAppearanceConfidence { get; init; }
    public int HybridConfidence { get; init; }
}

public sealed class VerificationResult
{
    public bool Verified { get; init; }
    public double Confidence { get; init; }
    public IReadOnlyList<string> EvidenceSources { get; init; } = [];
    public string Reasoning { get; init; } = string.Empty;
    public string? MatchedMessage { get; init; }
    public VerificationEvidence? Evidence { get; init; }
}

public sealed class VisualChatDetectionResult
{
    public bool Detected { get; init; }
    public string ChatName { get; init; } = string.Empty;
    public double Confidence { get; init; }
    public string Source { get; init; } = "OCR";
}

public sealed class UnreadBadgeDetectionResult
{
    public int UnreadCount { get; init; }
    public int UnreadChatCount { get; init; }
    public IReadOnlyList<WhatsAppSidebarChatInfo> UnreadChats { get; init; } = [];
    public double UnreadConfidence { get; init; }
    public string Source { get; init; } = "OCR";
    public string RawText { get; init; } = string.Empty;
}

public sealed class OcrDiagnosticsResult
{
    public bool Success { get; init; }
    public string Message { get; init; } = string.Empty;
    public byte[]? ImageBytes { get; init; }
    public string RecognizedText { get; init; } = string.Empty;
    public double Confidence { get; init; }
    public string DetectedChatName { get; init; } = string.Empty;
    public IReadOnlyList<string> DetectedMessages { get; init; } = [];
    public string? SavedSnapshotPath { get; init; }
}

public sealed class Phase9ACompletionReport
{
    public bool IsComplete { get; init; }
    public int ConsecutiveRuns { get; init; }
    public CapabilityReliabilityScores Capabilities { get; init; } = new();
    public string Summary { get; init; } = string.Empty;
}

public sealed class Phase9BCompletionReport
{
    public bool IsComplete { get; init; }
    public int ConsecutiveRuns { get; init; }
    public CapabilityReliabilityScores Capabilities { get; init; } = new();
    public string Summary { get; init; } = string.Empty;
}

public sealed class ProductionHarnessReport
{
    public int TotalRuns { get; init; }
    public int ProvenRuns { get; init; }
    public double ProvenRate { get; init; }
    public IReadOnlyDictionary<string, double> CapabilityProvenRates { get; init; } = new Dictionary<string, double>();
    public string Summary { get; init; } = string.Empty;
}

public sealed class CertificationRunRecord
{
    public int RunNumber { get; init; }
    public bool Pass { get; init; }
    public string Evidence { get; init; } = string.Empty;
    public double DurationMs { get; init; }
    public string? FailureReason { get; init; }
    public string? FailedStep { get; init; }
    public int RetryCount { get; init; }
    public RootCauseSummary? RootCause { get; init; }
    public IReadOnlyDictionary<string, bool> CapabilityResults { get; init; } = new Dictionary<string, bool>();
    public DateTime RanAtUtc { get; init; } = DateTime.UtcNow;
}

public sealed class RootCauseSummary
{
    public string Strategy { get; init; } = string.Empty;
    public string Selector { get; init; } = string.Empty;
    public double OcrConfidence { get; init; }
    public double VerificationConfidence { get; init; }
    public string ChatFingerprint { get; init; } = string.Empty;
    public string WindowState { get; init; } = string.Empty;
    public string FailureCluster { get; init; } = string.Empty;
    public string Summary { get; init; } = string.Empty;
}

public sealed class SelectorEffectivenessEntry
{
    public string SelectorId { get; init; } = string.Empty;
    public string Purpose { get; init; } = string.Empty;
    public double SuccessPercent { get; init; }
    public double FailurePercent { get; init; }
    public double AverageConfidence { get; init; }
    public string Recommendation { get; init; } = string.Empty;
}

public sealed class OcrRegionEffectivenessEntry
{
    public string Region { get; init; } = string.Empty;
    public int Attempts { get; init; }
    public int Successes { get; init; }
    public double SuccessPercent { get; init; }
    public double AverageConfidence { get; init; }
}

public sealed class SendPathCertificationEntry
{
    public string Path { get; init; } = string.Empty;
    public int SendAttempts { get; init; }
    public int SendProven { get; init; }
    public int VerifyProven { get; init; }
    public double SendSuccessPercent { get; init; }
    public double VerifySuccessPercent { get; init; }
}

public sealed class ProductionCertificationReport
{
    public int TotalRuns { get; init; }
    public int ProvenRuns { get; init; }
    public double ProvenRate { get; init; }
    public CapabilityReliabilityScores CapabilityScores { get; init; } = new();
    public bool IsCertified { get; init; }
    public string? BlockingCapability { get; init; }
    public double AverageDurationMs { get; init; }
    public IReadOnlyList<FailureReasonStat> TopFailures { get; init; } = [];
    public IReadOnlyList<FailureReasonStat> TopFailureClusters { get; init; } = [];
    public IReadOnlyList<SelectorEffectivenessEntry> SelectorEffectiveness { get; init; } = [];
    public IReadOnlyList<OcrRegionEffectivenessEntry> OcrRegionEffectiveness { get; init; } = [];
    public IReadOnlyList<SendPathCertificationEntry> SendPathCertification { get; init; } = [];
    public IReadOnlyList<CertificationRunRecord> Runs { get; init; } = [];
    public string Summary { get; init; } = string.Empty;
}

public sealed class Phase9CCompletionReport
{
    public bool IsComplete { get; init; }
    public int ConsecutiveRuns { get; init; }
    public CapabilityReliabilityScores Capabilities { get; init; } = new();
    public string? BlockingCapability { get; init; }
    public string Summary { get; init; } = string.Empty;
}

public sealed class VisualLayoutRegion
{
    public string Name { get; init; } = string.Empty;
    public double Confidence { get; init; }
    public int X { get; init; }
    public int Y { get; init; }
    public int Width { get; init; }
    public int Height { get; init; }
}

public sealed class WhatsAppVisualLayout
{
    public int WindowWidth { get; init; }
    public int WindowHeight { get; init; }
    public double OverallConfidence { get; init; }
    public IReadOnlyDictionary<string, VisualLayoutRegion> Regions { get; init; } = new Dictionary<string, VisualLayoutRegion>();
}

public sealed class VisualFingerprint
{
    public string ChatName { get; init; } = string.Empty;
    public IReadOnlyList<string> RecentMessages { get; init; } = [];
    public IReadOnlyList<string> Timestamps { get; init; } = [];
    public double Confidence { get; init; }
    public DateTime CapturedAtUtc { get; init; } = DateTime.UtcNow;
}

public sealed class MessageAppearanceResult
{
    public bool Appeared { get; init; }
    public double Confidence { get; init; }
    public string? MatchedText { get; init; }
    public double OcrConfidence { get; init; }
    public double RegionConfidence { get; init; }
}

public sealed class ParsedWhatsAppMessages
{
    public string ChatName { get; init; } = string.Empty;
    public IReadOnlyList<string> Messages { get; init; } = [];
    public IReadOnlyList<string> Senders { get; init; } = [];
    public IReadOnlyList<string> Timestamps { get; init; } = [];
    public double Confidence { get; init; }
}
