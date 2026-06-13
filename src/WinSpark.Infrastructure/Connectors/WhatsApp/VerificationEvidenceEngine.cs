using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using WinSpark.Domain.Interfaces.Connectors;
using WinSpark.Domain.Models.Connectors;

namespace WinSpark.Infrastructure.Connectors.WhatsApp;

public sealed class VerificationEvidenceEngine : IVerificationEvidenceEngine
{
    private const int UiaThreshold = 70;
    private const int KeyboardThreshold = 60;

    private static readonly Regex OcrTimeRegex = new(@"\b(\d{1,2}):(\d{2})\b", RegexOptions.Compiled);

    public VerificationEvidence Evaluate(
        string messageText,
        ChatFingerprint? beforeFingerprint,
        ChatFingerprint? afterFingerprint,
        bool messageVisible,
        bool notificationReceived,
        DateTime? sendTimestampUtc,
        bool manualConfirmation = false,
        OcrVerificationSignals? ocr = null)
    {
        var keyboardPath = WhatsAppOperationTrace.Instance.KeyboardInsertConfirmed ||
            WhatsAppOperationTrace.Instance.LastInputStrategy == WhatsAppKeyboardAutomation.StrategyName;

        var sendEvidenceComplete = WhatsAppOperationTrace.Instance.SendEvidenceComplete;
        var messageAppearance = ocr?.MessageAppearanceVisible == true ||
                                WhatsAppOperationTrace.Instance.MessageAppearanceVisible;

        if (keyboardPath)
            return EvaluateKeyboardPath(notificationReceived, sendEvidenceComplete, manualConfirmation, messageAppearance, ocr);

        return EvaluateUiaPath(
            messageText,
            beforeFingerprint, afterFingerprint, messageVisible, notificationReceived,
            sendTimestampUtc, manualConfirmation, ocr);
    }

    private static VerificationEvidence EvaluateKeyboardPath(
        bool notificationReceived,
        bool sendEvidenceComplete,
        bool manualConfirmation,
        bool messageAppearance,
        OcrVerificationSignals? ocr)
    {
        var scores = new Dictionary<string, int>();
        var total = 0;

        if (messageAppearance)
        {
            scores["MessageAppearance"] = 50;
            total += 50;
        }

        var correctChat = WhatsAppOperationTrace.Instance.KeyboardInsertConfirmed ||
                          WhatsAppOperationTrace.Instance.ComposeAreaFocused ||
                          WhatsAppOperationTrace.Instance.BeforeFingerprint is not null;
        if (correctChat)
        {
            scores["CorrectChat"] = 15;
            total += 15;
        }

        if (sendEvidenceComplete)
        {
            scores["SendEvidenceComplete"] = 25;
            total += 25;
        }

        if (ocr?.OcrMessageVisible == true && !messageAppearance)
        {
            scores["OCRMessage"] = 30;
            total += 30;
        }

        if (notificationReceived)
        {
            scores["NotificationConfirm"] = 15;
            total += 15;
        }

        if (manualConfirmation)
        {
            scores["ManualConfirm"] = 15;
            total += 15;
        }

        if (ocr?.HybridConfidence > 0 && total < ocr.HybridConfidence)
        {
            total = Math.Min(100, ocr.HybridConfidence);
            scores["Hybrid"] = ocr.HybridConfidence;
        }

        var summary = string.Join(", ", scores.Where(kv => kv.Value > 0).Select(kv => $"{kv.Key}+{kv.Value}"));
        if (total == 0)
            summary = "No keyboard verification evidence collected";

        return new VerificationEvidence
        {
            CorrectChat = correctChat,
            NotificationReceived = notificationReceived,
            ManualConfirmation = manualConfirmation,
            SendEvidenceComplete = sendEvidenceComplete,
            MessageAppearanceVisible = messageAppearance,
            OcrMessageVisible = ocr?.OcrMessageVisible ?? false,
            ConfidenceScore = Math.Min(100, total),
            Threshold = KeyboardThreshold,
            Summary = $"{summary} = {total}/100",
            SourceScores = scores
        };
    }

    private static VerificationEvidence EvaluateUiaPath(
        string messageText,
        ChatFingerprint? beforeFingerprint,
        ChatFingerprint? afterFingerprint,
        bool messageVisible,
        bool notificationReceived,
        DateTime? sendTimestampUtc,
        bool manualConfirmation,
        OcrVerificationSignals? ocr)
    {
        var scores = new Dictionary<string, int>();
        var total = 0;
        var ocrContext = WhatsAppOperationTrace.Instance.LastOcrContext;

        if (ocr?.MessageAppearanceVisible == true)
        {
            scores["MessageAppearance"] = 50;
            total += 50;
        }
        else if (messageVisible || ocr?.OcrMessageVisible == true)
        {
            var key = messageVisible ? "MessageVisible" : "OCRMessageVisible";
            scores[key] = 50;
            total += 50;
        }

        if (notificationReceived)
        {
            scores["Notification"] = 15;
            total += 15;
        }

        var fingerprintChatMatch = beforeFingerprint is not null && afterFingerprint is not null &&
                                   beforeFingerprint.MatchesContext(afterFingerprint);
        var ocrChatMatch = ocr?.OcrChatMatch == true ||
                           FuzzyChatNamesMatch(beforeFingerprint?.ChatName, afterFingerprint?.ChatName) ||
                           FuzzyChatNamesMatch(beforeFingerprint?.ChatName, ocrContext?.ChatName);
        var correctChat = fingerprintChatMatch || ocrChatMatch;

        if (correctChat)
        {
            scores[fingerprintChatMatch ? "CorrectChat" : "OCRChatMatch"] = 20;
            total += 20;
        }

        var sendTimeMatch = sendTimestampUtc.HasValue &&
                            (DateTime.UtcNow - sendTimestampUtc.Value).TotalMinutes < 5;
        var ocrTimeMatch = ocr?.OcrTimestampMatch == true ||
                           IsOcrTimestampNearSend(ocrContext, sendTimestampUtc);
        var timestampMatch = sendTimeMatch || ocrTimeMatch;

        if (timestampMatch)
        {
            scores[sendTimeMatch ? "TimestampMatch" : "OCRTimestampMatch"] = 10;
            total += 10;
        }

        var ocrContextMatch = ocr?.OcrContextMatch == true ||
                              IsMessageInOcrOutput(messageText, ocrContext);
        if (ocrContextMatch)
        {
            scores["OCRContextMatch"] = 20;
            total += 20;
        }

        if (manualConfirmation)
        {
            scores["ManualConfirm"] = 15;
            total += 15;
        }

        if (ocr?.HybridConfidence > 0 && total < ocr.HybridConfidence)
            total = Math.Min(100, Math.Max(total, ocr.HybridConfidence));

        Debug.WriteLine(
            $"OCR evidence: ContextMatch={ocrContextMatch} TimestampMatch={timestampMatch} ChatMatch={correctChat} Total={total}/100");

        var summary = string.Join(", ", scores.Where(kv => kv.Value > 0).Select(kv => $"{kv.Key}+{kv.Value}"));
        if (total == 0)
            summary = "No verification evidence collected";

        return new VerificationEvidence
        {
            MessageVisible = messageVisible,
            NotificationReceived = notificationReceived,
            CorrectChat = correctChat,
            TimestampMatch = timestampMatch,
            FingerprintMatch = beforeFingerprint is not null && afterFingerprint is not null && fingerprintChatMatch,
            ManualConfirmation = manualConfirmation,
            MessageAppearanceVisible = ocr?.MessageAppearanceVisible ?? false,
            OcrMessageVisible = ocr?.OcrMessageVisible ?? false,
            OcrChatMatch = ocrChatMatch,
            OcrTimestampMatch = ocrTimeMatch,
            OcrContextMatch = ocrContextMatch,
            ConfidenceScore = Math.Min(100, total),
            Threshold = UiaThreshold,
            Summary = $"{summary} = {total}/100",
            SourceScores = scores
        };
    }

    private static bool IsMessageInOcrOutput(string messageText, WhatsAppConversationContext? ocrContext)
    {
        if (string.IsNullOrWhiteSpace(messageText) || ocrContext is null)
            return false;

        if (ocrContext.RawOcrText.Contains(messageText, StringComparison.OrdinalIgnoreCase))
            return true;

        return ocrContext.VisibleMessages.Any(m =>
            m.Contains(messageText, StringComparison.OrdinalIgnoreCase));
    }

    private static bool IsOcrTimestampNearSend(WhatsAppConversationContext? ocrContext, DateTime? sendTimestampUtc)
    {
        if (ocrContext is null || !sendTimestampUtc.HasValue || ocrContext.Timestamps.Count == 0)
            return false;

        var sendLocal = sendTimestampUtc.Value.ToLocalTime();
        foreach (var line in ocrContext.Timestamps.AsEnumerable().Reverse())
        {
            if (!TryParseOcrTimestamp(line, out var parsed))
                continue;

            if (Math.Abs((parsed - sendLocal).TotalSeconds) <= 90)
                return true;
        }

        return (DateTime.UtcNow - sendTimestampUtc.Value).TotalSeconds <= 90;
    }

    private static bool TryParseOcrTimestamp(string line, out DateTime timestamp)
    {
        timestamp = default;
        var match = OcrTimeRegex.Match(line);
        if (!match.Success)
            return false;

        var hour = int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
        var minute = int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture);
        if (line.Contains("PM", StringComparison.OrdinalIgnoreCase) && hour < 12)
            hour += 12;
        if (line.Contains("AM", StringComparison.OrdinalIgnoreCase) && hour == 12)
            hour = 0;

        var now = DateTime.Now;
        timestamp = new DateTime(now.Year, now.Month, now.Day, hour, minute, 0, DateTimeKind.Local);
        return true;
    }

    private static bool FuzzyChatNamesMatch(string? a, string? b) =>
        VisualChatDetector.ChatNameMatchConfidence(a ?? string.Empty, b ?? string.Empty) >= 0.7;
}
