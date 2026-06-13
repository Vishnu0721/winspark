using WinSpark.Domain.Models.AI;
using WinSpark.Domain.Models.Vision;

namespace WinSpark.Infrastructure.Services.WhatsApp;

public sealed class WhatsAppOcrExtractionResult
{
    public IReadOnlyList<WhatsAppMessage> Messages { get; init; } = [];
    public string RawOcrText { get; init; } = string.Empty;
    public string Source { get; init; } = string.Empty;
    public WhatsAppCaptureTrace? Trace { get; init; }
    public OcrExtractionResult? LastOcr { get; init; }
    public WhatsAppCaptureFailureReason FailureReason { get; init; }
    public bool IsSuccess => Messages.Count > 0 && RawOcrText.Length > 0;
}
