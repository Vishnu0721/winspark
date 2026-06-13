using System.Text.Json;
using WinSpark.Domain.Models.Connectors;

namespace WinSpark.Infrastructure.Connectors.WhatsApp;

internal static class CapabilityEvidenceEvaluator
{
    public static CapabilityEvidence ForDetect(bool windowFound, string? windowTitle = null)
    {
        var proven = windowFound;
        return new CapabilityEvidence
        {
            Capability = ConnectorCapabilities.Detect,
            ClaimedSuccess = windowFound,
            ProvenSuccess = proven,
            EvidenceSummary = proven ? "WhatsApp window located" : "WhatsApp window not found",
            Details = windowTitle is null
                ? new Dictionary<string, string>()
                : new Dictionary<string, string> { ["windowTitle"] = windowTitle }
        };
    }

    public static CapabilityEvidence ForRead(bool claimed, string? content, string? strategy)
    {
        var textLen = content?.Length ?? 0;
        var isKeyboardOrNotify = strategy == WhatsAppKeyboardAutomation.StrategyName ||
            strategy == WhatsAppReadStrategies.NotificationExtraction ||
            strategy == WhatsAppReadStrategies.OcrFallback;

        if (isKeyboardOrNotify)
        {
            var proven = textLen > 0;
            return new CapabilityEvidence
            {
                Capability = ConnectorCapabilities.Read,
                ClaimedSuccess = claimed || proven,
                ProvenSuccess = proven,
                EvidenceSummary = proven
                    ? $"Text captured ({textLen} chars) via {strategy}"
                    : "No message text captured",
                Details = new Dictionary<string, string>
                {
                    ["strategy"] = strategy ?? string.Empty,
                    ["preview"] = Truncate(content, 80)
                }
            };
        }

        var hasText = WhatsAppUiAutomation.IsMeaningfulMessageContent(content);
        return new CapabilityEvidence
        {
            Capability = ConnectorCapabilities.Read,
            ClaimedSuccess = claimed,
            ProvenSuccess = claimed && hasText,
            EvidenceSummary = hasText
                ? $"Message text captured ({content!.Length} chars)"
                : claimed ? "Read claimed but no message text captured" : "No message text captured",
            Details = new Dictionary<string, string>
            {
                ["strategy"] = strategy ?? string.Empty,
                ["preview"] = Truncate(content, 80)
            }
        };
    }

    public static CapabilityEvidence ForFingerprint(bool captured, ChatFingerprint? fingerprint, double visualConfidence = 0)
    {
        var proven = captured && fingerprint is not null &&
                     (!string.IsNullOrWhiteSpace(fingerprint.ChatName) || !string.IsNullOrWhiteSpace(fingerprint.LastMessage) || visualConfidence >= 50);
        return new CapabilityEvidence
        {
            Capability = ConnectorCapabilities.Detect,
            ClaimedSuccess = captured,
            ProvenSuccess = proven,
            EvidenceSummary = proven
                ? $"Fingerprint: {fingerprint!.ChatName} | last='{Truncate(fingerprint.LastMessage, 40)}'"
                : "Chat fingerprint not captured",
            Details = new Dictionary<string, string>
            {
                ["chatName"] = fingerprint?.ChatName ?? string.Empty,
                ["sender"] = fingerprint?.RecentSender ?? string.Empty
            }
        };
    }

    public static CapabilityEvidence ForInput(bool claimed, string? strategy, string? selectorId, bool composeFocused = false)
    {
        var isKeyboard = strategy == WhatsAppKeyboardAutomation.StrategyName;
        var controlLocated = claimed && !string.IsNullOrWhiteSpace(strategy) && !isKeyboard;
        var keyboardReady = claimed && isKeyboard && composeFocused;
        var proven = controlLocated || keyboardReady;
        return new CapabilityEvidence
        {
            Capability = ConnectorCapabilities.Input,
            ClaimedSuccess = claimed,
            ProvenSuccess = proven,
            EvidenceSummary = controlLocated
                ? $"Input control located via {strategy}"
                : keyboardReady
                    ? "Compose area focused (keyboard path)"
                    : "Input control not found",
            Details = new Dictionary<string, string>
            {
                ["strategy"] = strategy ?? string.Empty,
                ["selector"] = selectorId ?? string.Empty,
                ["path"] = controlLocated ? "uia" : keyboardReady ? "keyboard" : "none"
            }
        };
    }

    public static CapabilityEvidence ForWrite(bool claimed, bool uiaInsertConfirmed, bool keyboardInsertConfirmed, string? strategy)
    {
        var proven = claimed && (uiaInsertConfirmed || keyboardInsertConfirmed);
        var path = uiaInsertConfirmed ? "uia" : keyboardInsertConfirmed ? "keyboard" : "none";
        return new CapabilityEvidence
        {
            Capability = ConnectorCapabilities.Write,
            ClaimedSuccess = claimed,
            ProvenSuccess = proven,
            EvidenceSummary = proven
                ? $"Text inserted ({path})"
                : claimed ? "Insert claimed but not confirmed" : "Text not inserted",
            Details = new Dictionary<string, string> { ["strategy"] = strategy ?? string.Empty, ["path"] = path }
        };
    }

    public static CapabilityEvidence ForSend(SendEvidenceResult result)
    {
        return new CapabilityEvidence
        {
            Capability = ConnectorCapabilities.Send,
            ClaimedSuccess = result.Success,
            ProvenSuccess = result.Proven,
            EvidenceSummary = result.Proven
                ? $"Send proven via {result.SendMethod} at {result.SendTimestampUtc:O}"
                : result.Message,
            Details = new Dictionary<string, string>
            {
                ["executionId"] = result.ExecutionId,
                ["sendMethod"] = result.SendMethod,
                ["chatContext"] = result.ChatContext
            }
        };
    }

    public static CapabilityEvidence ForSend(bool claimed, bool sendTriggered, string? sendMethod = null, string? executionId = null)
    {
        return new CapabilityEvidence
        {
            Capability = ConnectorCapabilities.Send,
            ClaimedSuccess = claimed,
            ProvenSuccess = claimed && sendTriggered,
            EvidenceSummary = sendTriggered
                ? $"Send action triggered via {sendMethod ?? "unknown"}"
                : "Send action not triggered",
            Details = new Dictionary<string, string>
            {
                ["sendTriggered"] = sendTriggered.ToString(),
                ["sendMethod"] = sendMethod ?? string.Empty,
                ["executionId"] = executionId ?? string.Empty
            }
        };
    }

    public static CapabilityEvidence ForVerify(VerificationEvidence evidence)
    {
        var hasProvenSource = evidence.PassesThreshold &&
            (evidence.MessageAppearanceVisible || evidence.MessageVisible || evidence.OcrMessageVisible ||
             evidence.NotificationReceived || evidence.SendEvidenceComplete);
        return new CapabilityEvidence
        {
            Capability = ConnectorCapabilities.Verify,
            ClaimedSuccess = evidence.ConfidenceScore > 0,
            ProvenSuccess = hasProvenSource,
            EvidenceSummary = hasProvenSource
                ? $"Verification passed ({evidence.ConfidenceScore}/100) — {evidence.Summary}"
                : $"Verification failed ({evidence.ConfidenceScore}/100) — {evidence.Summary}",
            Details = evidence.SourceScores.ToDictionary(kv => kv.Key, kv => kv.Value.ToString())
        };
    }

    public static CapabilityEvidence ForVerify(bool claimed, bool messageVisible, double confidence, int level)
    {
        return new CapabilityEvidence
        {
            Capability = ConnectorCapabilities.Verify,
            ClaimedSuccess = claimed,
            ProvenSuccess = messageVisible,
            EvidenceSummary = messageVisible
                ? "Message visible after send"
                : claimed
                    ? $"Verification claimed (L{level}, {confidence:P0}) but message not visible"
                    : "Message not visible after send",
            Details = new Dictionary<string, string>
            {
                ["messageVisible"] = messageVisible.ToString(),
                ["confidence"] = confidence.ToString("F2"),
                ["level"] = level.ToString()
            }
        };
    }

    public static CapabilityEvidence ForFingerprintValidation(bool valid, string reason) => new()
    {
        Capability = ConnectorCapabilities.Verify,
        ClaimedSuccess = valid,
        ProvenSuccess = valid,
        EvidenceSummary = reason
    };

    public static string ToJson(CapabilityEvidence evidence) =>
        JsonSerializer.Serialize(evidence, new JsonSerializerOptions { WriteIndented = false });

    public static CapabilityEvidence? FromJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return null;
        try { return JsonSerializer.Deserialize<CapabilityEvidence>(json); }
        catch { return null; }
    }

    private static string Truncate(string? text, int max) =>
        string.IsNullOrEmpty(text) ? string.Empty : text.Length <= max ? text : text[..max] + "…";
}
