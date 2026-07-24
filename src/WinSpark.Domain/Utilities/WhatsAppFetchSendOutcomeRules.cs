using WinSpark.Domain.Entities;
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

    /// <summary>
    /// Fetch-Webhook: paste+Enter succeeded, active header was confirmed before paste,
    /// and no explicit wrong chat is visible after send.
    /// </summary>
    public static bool TrustFetchRelayPasteDelivery(
        bool pasteAttempted,
        bool enterDelivered,
        bool explicitWrongChatOnScreen,
        bool targetHeaderConfirmedBeforePaste) =>
        pasteAttempted &&
        enterDelivered &&
        targetHeaderConfirmedBeforePaste &&
        !explicitWrongChatOnScreen;

    /// <summary>
    /// True when a message has been stuck in Sending longer than a single automation run.
    /// Uses NextRetryUtc as the stale deadline when set; otherwise falls back to FetchUtc.
    /// </summary>
    public static bool IsStaleSending(
        WhatsAppFetchRelayMessageState state,
        DateTime? nextRetryUtc,
        DateTime fetchUtc,
        DateTime utcNow,
        int staleSeconds = FetchWebhookDefaults.SendingStaleSeconds)
    {
        if (state != WhatsAppFetchRelayMessageState.Sending)
            return false;

        if (staleSeconds <= 0)
            return false;

        if (nextRetryUtc.HasValue)
            return nextRetryUtc.Value <= utcNow;

        return fetchUtc.AddSeconds(staleSeconds) <= utcNow;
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
