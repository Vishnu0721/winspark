using System.Collections.Concurrent;
using WinSpark.Domain.Models.Connectors;

namespace WinSpark.Infrastructure.Connectors.WhatsApp;

public static class OcrFailureAnalytics
{
    private static readonly ConcurrentQueue<FailureRecord> Records = new();
    private const int MaxRecords = 500;

    public static void Record(
        string testName,
        string? failureReason,
        double ocrConfidence,
        double regionConfidence,
        double verificationConfidence,
        string? detail = null)
    {
        var cause = ClassifyCause(failureReason, ocrConfidence, regionConfidence, verificationConfidence);
        Records.Enqueue(new FailureRecord
        {
            TestName = testName,
            Cause = cause,
            OcrConfidence = ocrConfidence,
            RegionConfidence = regionConfidence,
            VerificationConfidence = verificationConfidence,
            Detail = detail ?? failureReason ?? string.Empty,
            RecordedAtUtc = DateTime.UtcNow
        });

        while (Records.Count > MaxRecords && Records.TryDequeue(out _)) { }
    }

    public static IReadOnlyList<FailureReasonStat> GetTopCauses(int take = 5)
    {
        var items = Records.ToArray();
        if (items.Length == 0)
            return [];

        var grouped = items
            .GroupBy(r => r.Cause)
            .OrderByDescending(g => g.Count())
            .Take(take)
            .Select(g => new FailureReasonStat
            {
                Reason = g.Key,
                Count = g.Count(),
                Percentage = g.Count() * 100.0 / items.Length
            })
            .ToList();

        return grouped;
    }

    private static string ClassifyCause(string? failureReason, double ocr, double region, double verify)
    {
        if (ocr < 50)
            return "Low OCR Confidence";
        if (region < 55)
            return "Low Region Confidence";
        if (verify < 60)
            return "Low Verification Confidence";

        var reason = failureReason ?? string.Empty;
        if (reason.Contains("not visible", StringComparison.OrdinalIgnoreCase))
            return "Message Not Visible";
        if (reason.Contains("No chat", StringComparison.OrdinalIgnoreCase))
            return "No Chat Open";
        if (reason.Contains("Read", StringComparison.OrdinalIgnoreCase))
            return "Read Failure";
        if (reason.Contains("Send", StringComparison.OrdinalIgnoreCase))
            return "Send Failure";

        return string.IsNullOrWhiteSpace(reason) ? "Unknown Failure" : reason.Length > 48 ? reason[..48] : reason;
    }

    private sealed class FailureRecord
    {
        public string TestName { get; init; } = string.Empty;
        public string Cause { get; init; } = string.Empty;
        public double OcrConfidence { get; init; }
        public double RegionConfidence { get; init; }
        public double VerificationConfidence { get; init; }
        public string Detail { get; init; } = string.Empty;
        public DateTime RecordedAtUtc { get; init; }
    }
}
