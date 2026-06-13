using WinSpark.Domain.Interfaces.Connectors;
using WinSpark.Domain.Models.Connectors;

namespace WinSpark.Infrastructure.Connectors.WhatsApp;

public sealed class ReliabilityFailureClusterService : IReliabilityFailureClusterService
{
    public string ClassifyFailure(string? testName, string? failureReason, double ocrConfidence, double verifyConfidence)
    {
        var reason = failureReason ?? string.Empty;
        var step = testName ?? string.Empty;

        if (reason.Contains("focus", StringComparison.OrdinalIgnoreCase) ||
            reason.Contains("foreground", StringComparison.OrdinalIgnoreCase))
            return "FocusLost";

        if (reason.Contains("input", StringComparison.OrdinalIgnoreCase) ||
            reason.Contains("compose", StringComparison.OrdinalIgnoreCase) ||
            step.Contains("Input", StringComparison.OrdinalIgnoreCase))
            return "InputNotFound";

        if (ocrConfidence < 55 || reason.Contains("OCR", StringComparison.OrdinalIgnoreCase) ||
            reason.Contains("read", StringComparison.OrdinalIgnoreCase) && ocrConfidence < 70)
            return "OCRFailure";

        if (step.Contains("Verify", StringComparison.OrdinalIgnoreCase) ||
            verifyConfidence < 70 ||
            reason.Contains("not visible", StringComparison.OrdinalIgnoreCase) ||
            reason.Contains("verification", StringComparison.OrdinalIgnoreCase))
            return "VerificationFailure";

        if (reason.Contains("chat", StringComparison.OrdinalIgnoreCase) ||
            reason.Contains("context changed", StringComparison.OrdinalIgnoreCase) ||
            reason.Contains("fingerprint", StringComparison.OrdinalIgnoreCase))
            return "WrongChat";

        if (reason.Contains("webview", StringComparison.OrdinalIgnoreCase) ||
            reason.Contains("blocked", StringComparison.OrdinalIgnoreCase))
            return "WebViewBlocked";

        if (reason.Contains("notification", StringComparison.OrdinalIgnoreCase))
            return "NotificationMissing";

        return "VerificationFailure";
    }

    public IReadOnlyList<FailureReasonStat> GetTopClusters(int take = 5) =>
        CertificationRunStore.GetTopClusters(take);
}
