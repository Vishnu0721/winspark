using WinSpark.Domain.Models.Connectors;

namespace WinSpark.Infrastructure.Connectors.WhatsApp;

internal static class CertificationRetryPolicy
{
    public const int MaxRetries = 2;

    public static bool IsSendStatusUnknown() =>
        WhatsAppOperationTrace.Instance.SendTriggered &&
        !WhatsAppOperationTrace.Instance.SendEvidenceComplete;

    public static bool ShouldNeverResend() => IsSendStatusUnknown();

    public static bool IsRetryable(IReadOnlyList<ConnectorValidationRunResult> results)
    {
        if (ShouldNeverResend())
            return false;

        var failed = results.FirstOrDefault(r =>
            r.Status == HarnessStepStatus.Fail && !r.ProvenSuccess);
        if (failed is null)
            return false;

        if (failed.TestName.Contains("Send", StringComparison.OrdinalIgnoreCase))
            return false;

        var reason = failed.FailureReason ?? failed.EvidenceSummary ?? string.Empty;
        return reason.Contains("focus", StringComparison.OrdinalIgnoreCase) ||
               reason.Contains("foreground", StringComparison.OrdinalIgnoreCase) ||
               reason.Contains("OCR", StringComparison.OrdinalIgnoreCase) ||
               reason.Contains("input", StringComparison.OrdinalIgnoreCase) ||
               WhatsAppOperationTrace.Instance.LastOcrConfidence < 55;
    }
}
