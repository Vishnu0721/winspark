using WinSpark.Domain.Interfaces.Connectors;
using WinSpark.Domain.Interfaces.Vision;
using WinSpark.Infrastructure.Vision;
using WinSpark.Domain.Models;
using WinSpark.Domain.Models.Connectors;
using WinSpark.Domain.Models.Vision;

namespace WinSpark.Infrastructure.Connectors.WhatsApp;

public sealed class VisualFingerprintService : IVisualFingerprintService
{
    private readonly IWindowVisualCaptureService _capture;
    private readonly IWhatsAppOcrReader _ocrReader;
    private readonly IWhatsAppVisualLayoutService _layout;

    public VisualFingerprintService(
        IWindowVisualCaptureService capture,
        IWhatsAppOcrReader ocrReader,
        IWhatsAppVisualLayoutService layout)
    {
        _capture = capture;
        _ocrReader = ocrReader;
        _layout = layout;
    }

    public async Task<VisualFingerprint> CaptureAsync(WindowInfo window, CancellationToken cancellationToken = default)
    {
        var context = await _ocrReader.ReadConversationAsync(window, cancellationToken).ConfigureAwait(false);
        var (w, h) = WindowCaptureNative.GetWindowSize(window.Handle);
        var layout = _layout.GetLayout(w, h);

        return new VisualFingerprint
        {
            ChatName = context.ChatName,
            RecentMessages = context.VisibleMessages.TakeLast(5).ToList(),
            Timestamps = context.Timestamps.TakeLast(3).ToList(),
            Confidence = (context.Confidence + layout.OverallConfidence) / 2.0,
            CapturedAtUtc = DateTime.UtcNow
        };
    }

    public (bool Match, double Confidence, string Reason) ValidateFuzzy(VisualFingerprint before, VisualFingerprint after)
    {
        if (string.IsNullOrWhiteSpace(before.ChatName) || string.IsNullOrWhiteSpace(after.ChatName))
            return (false, 0, "Missing chat name in visual fingerprint");

        var chatScore = FuzzyMatch(before.ChatName, after.ChatName) ? 40.0 : 0.0;
        if (chatScore == 0)
            return (false, 0, $"Chat changed: '{before.ChatName}' → '{after.ChatName}'");

        var messageOverlap = ComputeMessageOverlap(before.RecentMessages, after.RecentMessages);
        var timestampOverlap = before.Timestamps.Intersect(after.Timestamps, StringComparer.OrdinalIgnoreCase).Count();
        var timestampScore = Math.Min(20, timestampOverlap * 10);
        var confidence = Math.Clamp(chatScore + messageOverlap + timestampScore, 0, 100);
        var match = confidence >= 50;

        return (match, confidence, match
            ? $"Visual fingerprint match ({confidence:F0}/100)"
            : $"Visual fingerprint weak ({confidence:F0}/100)");
    }

    private static double ComputeMessageOverlap(IReadOnlyList<string> before, IReadOnlyList<string> after)
    {
        if (before.Count == 0 || after.Count == 0)
            return 15;

        var matches = 0;
        foreach (var msg in before)
        {
            if (after.Any(a => FuzzyMatch(msg, a)))
                matches++;
        }
        return Math.Min(40, matches * 15.0);
    }

    private static bool FuzzyMatch(string a, string b)
    {
        if (string.IsNullOrWhiteSpace(a) || string.IsNullOrWhiteSpace(b))
            return false;
        if (a.Equals(b, StringComparison.OrdinalIgnoreCase))
            return true;
        var shorter = a.Length <= b.Length ? a : b;
        var longer = a.Length > b.Length ? a : b;
        return longer.Contains(shorter, StringComparison.OrdinalIgnoreCase);
    }
}
