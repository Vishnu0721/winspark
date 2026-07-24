using WinSpark.Domain.Entities;
using WinSpark.Domain.Models.Connectors;
using WinSpark.Domain.Utilities;

namespace WinSpark.Tests.Services;

public sealed class WhatsAppFetchSendOutcomeTests
{
    [Fact]
    public void ResolvePostPasteOutcome_InconclusiveOcrYieldsUnknownNotDelivered()
    {
        var outcome = WhatsAppFetchSendOutcomeRules.ResolvePostPasteOutcome(
            pasteAttempted: true,
            enterDelivered: true,
            wrongChatDetected: false,
            positiveDeliveryEvidence: false);

        Assert.Equal(WhatsAppSendOutcome.Unknown, outcome);
        Assert.NotEqual(WhatsAppSendOutcome.Delivered, outcome);
    }

    [Fact]
    public void IsStaleSending_UsesNextRetryDeadline()
    {
        var now = DateTime.UtcNow;
        Assert.False(WhatsAppFetchSendOutcomeRules.IsStaleSending(
            WhatsAppFetchRelayMessageState.Sending,
            nextRetryUtc: now.AddSeconds(30),
            fetchUtc: now.AddMinutes(-5),
            utcNow: now));

        Assert.True(WhatsAppFetchSendOutcomeRules.IsStaleSending(
            WhatsAppFetchRelayMessageState.Sending,
            nextRetryUtc: now.AddSeconds(-1),
            fetchUtc: now.AddMinutes(-5),
            utcNow: now));
    }

    [Fact]
    public void IsStaleSending_FallsBackToFetchUtcWhenNoDeadline()
    {
        var now = DateTime.UtcNow;
        Assert.False(WhatsAppFetchSendOutcomeRules.IsStaleSending(
            WhatsAppFetchRelayMessageState.Sending,
            nextRetryUtc: null,
            fetchUtc: now.AddSeconds(-30),
            utcNow: now,
            staleSeconds: 90));

        Assert.True(WhatsAppFetchSendOutcomeRules.IsStaleSending(
            WhatsAppFetchRelayMessageState.Sending,
            nextRetryUtc: null,
            fetchUtc: now.AddSeconds(-120),
            utcNow: now,
            staleSeconds: 90));

        Assert.False(WhatsAppFetchSendOutcomeRules.IsStaleSending(
            WhatsAppFetchRelayMessageState.Pending,
            nextRetryUtc: null,
            fetchUtc: now.AddMinutes(-10),
            utcNow: now));
    }

    [Fact]
    public void TrustFetchRelayPasteDelivery_WhenPasteEnterOkAndNoWrongChat()
    {
        Assert.True(WhatsAppFetchSendOutcomeRules.TrustFetchRelayPasteDelivery(
            pasteAttempted: true,
            enterDelivered: true,
            explicitWrongChatOnScreen: false,
            targetHeaderConfirmedBeforePaste: true));

        Assert.False(WhatsAppFetchSendOutcomeRules.TrustFetchRelayPasteDelivery(
            pasteAttempted: true,
            enterDelivered: true,
            explicitWrongChatOnScreen: false,
            targetHeaderConfirmedBeforePaste: false));

        Assert.False(WhatsAppFetchSendOutcomeRules.TrustFetchRelayPasteDelivery(
            pasteAttempted: true,
            enterDelivered: true,
            explicitWrongChatOnScreen: true,
            targetHeaderConfirmedBeforePaste: true));

        Assert.False(WhatsAppFetchSendOutcomeRules.TrustFetchRelayPasteDelivery(
            pasteAttempted: false,
            enterDelivered: true,
            explicitWrongChatOnScreen: false,
            targetHeaderConfirmedBeforePaste: true));
    }

    [Fact]
    public void ResolvePostPasteOutcome_PositiveEvidenceYieldsDelivered()
    {
        var outcome = WhatsAppFetchSendOutcomeRules.ResolvePostPasteOutcome(
            pasteAttempted: true,
            enterDelivered: true,
            wrongChatDetected: false,
            positiveDeliveryEvidence: true);

        Assert.Equal(WhatsAppSendOutcome.Delivered, outcome);
        Assert.True(WhatsAppGroupSendResult.Delivered("ok").Verified);
    }

    [Fact]
    public void IsNoUsableChatState_ArchivedOrNoComposeYieldsFailureState()
    {
        Assert.True(WhatsAppFetchSendOutcomeRules.IsNoUsableChatState(
            emptyWelcomeUntargeted: false,
            archivedOrTransitional: true,
            composeNeverAvailable: false));

        Assert.True(WhatsAppFetchSendOutcomeRules.IsNoUsableChatState(
            emptyWelcomeUntargeted: false,
            archivedOrTransitional: false,
            composeNeverAvailable: true));

        Assert.True(WhatsAppFetchSendOutcomeRules.IsNoUsableChatState(
            emptyWelcomeUntargeted: true,
            archivedOrTransitional: false,
            composeNeverAvailable: false));
    }

    [Fact]
    public void ShouldFallBackToFullNavigation_WhenStaleSessionHeaderMismatch()
    {
        Assert.True(WhatsAppFetchSendOutcomeRules.ShouldFallBackToFullNavigation(headerConfirmedBeforePaste: false));
        Assert.False(WhatsAppFetchSendOutcomeRules.ShouldFallBackToFullNavigation(headerConfirmedBeforePaste: true));
    }

    [Theory]
    [InlineData(WhatsAppSendOutcome.Delivered, "Delivered and verified in chat")]
    [InlineData(WhatsAppSendOutcome.Unknown, "Sent — delivery unconfirmed")]
    [InlineData(WhatsAppSendOutcome.Failed, "Failed — no chat")]
    public void ActivityLogMessage_NeverMapsUnknownToVerified(WhatsAppSendOutcome outcome, string expectedFragment)
    {
        var message = WhatsAppFetchSendOutcomeRules.ActivityLogMessage(
            outcome,
            outcome == WhatsAppSendOutcome.Failed ? "no chat" : string.Empty);

        Assert.Contains(expectedFragment, message, StringComparison.Ordinal);
        Assert.DoesNotContain("Sent and verified", message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void WhatsAppGroupSendResult_UnknownIsNotVerified()
    {
        var result = WhatsAppGroupSendResult.Unknown("paste ok");
        Assert.True(result.Success);
        Assert.False(result.Verified);
        Assert.Equal(WhatsAppSendOutcome.Unknown, result.Outcome);
    }
}
