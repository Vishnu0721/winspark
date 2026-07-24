using WinSpark.Domain.Entities;
using WinSpark.Domain.Models.Connectors;
using WinSpark.Domain.Models.Vision;
using WinSpark.Domain.Utilities;
using WinSpark.Infrastructure.Connectors.WhatsApp;
using WinSpark.Infrastructure.Services.WhatsApp;

namespace WinSpark.Tests.Services;

/// <summary>
/// Phase 5 CI guardrails — locks Phases 1–4 reliability contracts.
/// Failures here must block packaging (see scripts/package-winspark.ps1).
/// Does not exercise live WhatsApp; pure unit locks only.
/// </summary>
public sealed class WhatsAppReliabilityGuardrailTests
{
    private const int Width = 1280;
    private const int Height = 800;

    [Fact]
    public void Phase2_SidebarOnlyName_MustNotAuthorizePaste()
    {
        var snap = Snapshot(
            """
            Chats
            Pravallika
            Infosys
            Type a message
            """,
            Line("Pravallika", 80, 140, 160, 22),
            Line("Infosys", 520, 36, 120, 24),
            Line("Type a message", 520, 740, 180, 22));

        Assert.True(WhatsAppFullWindowScreenOcr.NameAppearsInSnapshot(snap, "Pravallika"));
        Assert.False(WhatsAppFullWindowScreenOcr.RightPaneHeaderMatches(snap, "Pravallika"));
        // Search/verify may still accept sidebar; send/open/paste must not.
        Assert.True(WhatsAppFullWindowScreenOcr.ConfirmsTargetConversation(snap, "Pravallika", composeReady: true));
        Assert.False(WhatsAppFullWindowScreenOcr.ConfirmsTargetForPaste(snap, "Pravallika", composeReady: true));
        Assert.False(WhatsAppFullWindowScreenOcr.LiveConversationReadyForPaste(snap, "Pravallika", composeReady: true));
        Assert.True(WhatsAppFullWindowScreenOcr.ShowsClearlyDifferentChat(snap, "Pravallika"));
    }

    [Fact]
    public void Phase2_RightPaneHeader_StillAuthorizesPaste()
    {
        var snap = Snapshot(
            """
            Chats
            Greeshmqha CsE
            online
            Type a message
            """,
            Line("Greeshmqha CsE", 520, 36, 180, 24),
            Line("Type a message", 520, 740, 180, 22));

        Assert.True(WhatsAppFullWindowScreenOcr.LiveConversationReadyForPaste(
            snap, "Greeshmitha Cse", composeReady: true));
    }

    [Fact]
    public void Phase3_StaleSending_UsesDeadlineAndFetchUtcFallback()
    {
        var now = DateTime.UtcNow;

        Assert.True(WhatsAppFetchSendOutcomeRules.IsStaleSending(
            WhatsAppFetchRelayMessageState.Sending,
            nextRetryUtc: now.AddSeconds(-1),
            fetchUtc: now,
            utcNow: now,
            staleSeconds: FetchWebhookDefaults.SendingStaleSeconds));

        Assert.False(WhatsAppFetchSendOutcomeRules.IsStaleSending(
            WhatsAppFetchRelayMessageState.Sending,
            nextRetryUtc: now.AddSeconds(60),
            fetchUtc: now.AddMinutes(-10),
            utcNow: now,
            staleSeconds: FetchWebhookDefaults.SendingStaleSeconds));

        Assert.True(WhatsAppFetchSendOutcomeRules.IsStaleSending(
            WhatsAppFetchRelayMessageState.Sending,
            nextRetryUtc: null,
            fetchUtc: now.AddSeconds(-(FetchWebhookDefaults.SendingStaleSeconds + 5)),
            utcNow: now,
            staleSeconds: FetchWebhookDefaults.SendingStaleSeconds));
    }

    [Fact]
    public void Phase3_TrustPasteDelivery_RequiresHeaderConfirmAndNoWrongChat()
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
    }

    [Fact]
    public void Phase3_UnknownOutcome_NeverMapsToDeliveredActivity()
    {
        var message = WhatsAppFetchSendOutcomeRules.ActivityLogMessage(
            WhatsAppSendOutcome.Unknown, string.Empty);

        Assert.Contains("delivery unconfirmed", message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Delivered and verified", message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Phase5_SendingStaleSeconds_ExceedsTypicalSendWindow()
    {
        // Must stay above a normal send (~60s) so active sends are not revived mid-flight.
        Assert.True(FetchWebhookDefaults.SendingStaleSeconds >= 75);
        Assert.Equal(2, FetchWebhookDefaults.MaxSendAttempts);
    }

    [Fact]
    public void SendReopen_DoesNotCacheSearchOverlayCoordsForSidebarClick()
    {
        Assert.Equal((0, 0), WhatsAppGroupSender.SidebarCacheCoordsFromOpen("Search", 120, 240));
        Assert.Equal((0, 0), WhatsAppGroupSender.SidebarCacheCoordsFromOpen("Search+Unverified", 120, 240));
        Assert.Equal((120, 240), WhatsAppGroupSender.SidebarCacheCoordsFromOpen("OcrSidebar", 120, 240));
        Assert.Equal((0, 0), WhatsAppGroupSender.SidebarCacheCoordsFromOpen("SidebarOnly", 0, 240));
    }

    [Fact]
    public void Step3_HeaderOcrBlind_FailFastAfterThreeComposeReadyAttempts()
    {
        // Compose ready + empty right-pane header + target name not on screen
        // (Dark-theme blind spot). Must not authorize paste.
        var snap = Snapshot(
            """
            Chats
            Infosys
            Type a message
            """,
            Line("Infosys", 80, 140, 120, 22),
            Line("Type a message", 520, 740, 180, 22));

        var diagnostic = WhatsAppFullWindowScreenOcr.DiagnoseLiveConversationReadyForPaste(
            snap, "Pravallika", composeReady: true);

        Assert.True(string.IsNullOrWhiteSpace(diagnostic.RightPaneHeaderLine));
        Assert.False(diagnostic.ConfirmsTarget);
        Assert.False(diagnostic.ReadyForPaste);
        Assert.True(WhatsAppFullWindowScreenOcr.IsHeaderOcrBlindForConfirm(diagnostic));
        Assert.False(WhatsAppFullWindowScreenOcr.ShouldFailFastOnHeaderOcrBlind(2));
        Assert.True(WhatsAppFullWindowScreenOcr.ShouldFailFastOnHeaderOcrBlind(3));
        Assert.Equal(3, WhatsAppFullWindowScreenOcr.ConfirmOpenHeaderBlindFailFastAttempts);
        Assert.Contains("Dark theme", WhatsAppChatOpenFailureMessages.HeaderOcrUnreadable("Pravallika"),
            StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Step3_HeaderOcrBlind_DoesNotTriggerWhenRightPaneHeaderReadable()
    {
        var snap = Snapshot(
            """
            Chats
            Greeshmqha CsE
            Type a message
            """,
            Line("Greeshmqha CsE", 520, 36, 180, 24),
            Line("Type a message", 520, 740, 180, 22));

        var diagnostic = WhatsAppFullWindowScreenOcr.DiagnoseLiveConversationReadyForPaste(
            snap, "Greeshmitha Cse", composeReady: true);

        Assert.False(WhatsAppFullWindowScreenOcr.IsHeaderOcrBlindForConfirm(diagnostic));
        Assert.True(diagnostic.ReadyForPaste);
    }

    [Fact]
    public void Reliability_RecoveredRetryIsDueImmediatelyForRetrySweep()
    {
        // Recovered rows must be Retrying + due so ProcessRetries can deliver without a new webhook body.
        var now = DateTime.UtcNow;
        Assert.True(WhatsAppFetchSendOutcomeRules.IsStaleSending(
            WhatsAppFetchRelayMessageState.Sending,
            nextRetryUtc: now.AddSeconds(-1),
            fetchUtc: now.AddMinutes(-5),
            utcNow: now));

        Assert.False(WhatsAppFetchSendOutcomeRules.IsStaleSending(
            WhatsAppFetchRelayMessageState.Retrying,
            nextRetryUtc: now,
            fetchUtc: now.AddMinutes(-5),
            utcNow: now));
    }

    private static WhatsAppFullWindowScreenOcr.Snapshot Snapshot(string text, params RecognizedTextLine[] lines) =>
        new(new OcrExtractionResult
        {
            Success = true,
            Text = text,
            Lines = lines
        }, Width, Height);

    private static RecognizedTextLine Line(string text, int x, int y, int w, int h) =>
        new()
        {
            Text = text,
            BoundingBox = new TextBoundingBox { X = x, Y = y, Width = w, Height = h }
        };
}
