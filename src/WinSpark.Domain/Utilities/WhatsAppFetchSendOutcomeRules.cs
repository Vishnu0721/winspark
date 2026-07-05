using WinSpark.Domain.Models.Connectors;

namespace WinSpark.Domain.Utilities;

/// <summary>Pure rules for classifying Fetch-Webhook send results (unit-testable).</summary>
public static class WhatsAppFetchSendOutcomeRules
{
    public static WhatsAppSendOutcome ResolvePostPasteOutcome(
        bool pasteAttempted,
        bool enterDelivered,
        bool wrongChatDetected,
        bool positiveDeliveryEvidence)
    {
        if (!pasteAttempted || !enterDelivered || wrongChatDetected)
            return WhatsAppSendOutcome.Failed;

        return positiveDeliveryEvidence
            ? WhatsAppSendOutcome.Delivered
            : WhatsAppSendOutcome.Unknown;
    }

    /// <summary>Session fast-path must not send when the live header no longer matches the target.</summary>
    public static bool ShouldFallBackToFullNavigation(bool headerConfirmedBeforePaste) =>
        !headerConfirmedBeforePaste;

    public static bool IsNoUsableChatState(
        bool emptyWelcomeUntargeted,
        bool archivedOrTransitional,
        bool composeNeverAvailable) =>
        emptyWelcomeUntargeted || archivedOrTransitional || composeNeverAvailable;

    public static string ActivityLogMessage(WhatsAppSendOutcome outcome, string detail) =>
        outcome switch
        {
            WhatsAppSendOutcome.Delivered => "Delivered and verified in chat",
            WhatsAppSendOutcome.Unknown => "Sent — delivery unconfirmed",
            _ => string.IsNullOrWhiteSpace(detail)
                ? "Failed — send could not complete"
                : $"Failed — {detail}"
        };

    public static string BindingFetchState(WhatsAppSendOutcome outcome) =>
        outcome switch
        {
            WhatsAppSendOutcome.Delivered => "sent-verified",
            WhatsAppSendOutcome.Unknown => "sent-unconfirmed",
            _ => "send-failed"
        };
}
