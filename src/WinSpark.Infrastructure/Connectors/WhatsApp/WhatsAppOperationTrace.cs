using WinSpark.Domain.Models.Connectors;

namespace WinSpark.Infrastructure.Connectors.WhatsApp;

public sealed class WhatsAppOperationTrace
{
    private static readonly AsyncLocal<WhatsAppOperationTrace?> CurrentTrace = new();

    public static WhatsAppOperationTrace Instance => CurrentTrace.Value ??= new WhatsAppOperationTrace();

    public string? StrategyUsed { get; set; }
    public string? SelectorUsed { get; set; }
    public string? LastInputStrategy { get; set; }
    public string? LastReadStrategy { get; set; }
    public string? LastInsertedText { get; set; }
    public bool UiaInsertConfirmed { get; set; }
    public bool KeyboardInsertConfirmed { get; set; }
    public bool ComposeAreaFocused { get; set; }
    public string? ExecutionId { get; set; }
    public string? SendMethod { get; set; }
    public ChatFingerprint? BeforeFingerprint { get; set; }
    public ChatFingerprint? AfterFingerprint { get; set; }
    public VerificationEvidence? LastVerificationEvidence { get; set; }
    public WhatsAppConversationContext? LastOcrContext { get; set; }
    public bool ManualVerificationConfirmed { get; set; }
    public bool SendTriggered { get; set; }
    public bool SendEvidenceComplete { get; set; }
    public string? PreSendTitle { get; set; }
    public string? PostSendTitle { get; set; }
    public string? PostSendClipboard { get; set; }
    public string? LastReadContent { get; set; }
    public DateTime? LastSendUtc { get; set; }
    public bool MessageVisibleInChat { get; set; }
    public bool MessageAppearanceVisible { get; set; }
    public double LastOcrConfidence { get; set; }
    public double LastRegionConfidence { get; set; }
    public double LastVerifyConfidence { get; set; }
    public int LastVerifyLevel { get; set; }

    public static void Reset()
    {
        var t = Instance;
        t.StrategyUsed = null;
        t.SelectorUsed = null;
    }
}
