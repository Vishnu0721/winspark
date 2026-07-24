using WinSpark.Domain.Models.Vision;
using WinSpark.Infrastructure.Services.WhatsApp;

namespace WinSpark.Tests.Services;

public sealed class WhatsAppFullWindowScreenOcrTests
{
    private const int Width = 1280;
    private const int Height = 800;

    [Fact]
    public void ConfirmsTargetConversation_AcceptsContactInLeftSearchPanelWithCompose()
    {
        var snap = Snapshot(
            """
            Chats
            Pravallika
            Groups in common
            Infosys
            Type a message
            """,
            Line("Pravallika", 80, 140, 160, 22),
            Line("Pravallika", 520, 36, 140, 24),
            Line("Type a message", 520, 740, 180, 22));

        Assert.True(WhatsAppFullWindowScreenOcr.ConfirmsTargetConversation(snap, "Pravallika"));
    }

    [Fact]
    public void ConfirmsTargetConversation_AcceptsGroupSearchRowWithUiaCompose()
    {
        var snap = Snapshot(
            """
            Chats
            AWS Project Squad
            Messages
            Type a message
            """,
            Line("AWS Project Squad", 90, 150, 200, 22),
            Line("AWS Project Squad", 540, 40, 180, 24));

        Assert.True(WhatsAppFullWindowScreenOcr.ConfirmsTargetConversation(snap, "AWS Project Squad", composeReady: true));
    }

    [Fact]
    public void ShowsClearlyDifferentChat_ReturnsFalseWhenDetectedNameMatchesTarget()
    {
        var snap = Snapshot(
            "Pravallika\nType a message",
            Line("Pravallika", 520, 36, 140, 24),
            Line("Type a message", 520, 740, 180, 22));

        Assert.False(WhatsAppFullWindowScreenOcr.ShowsClearlyDifferentChat(snap, "Pravallika"));
    }

    [Fact]
    public void NamesFuzzyMatch_TreatsExactContactNameAsMatch()
    {
        Assert.True(WhatsAppFullWindowScreenOcr.NamesFuzzyMatch("Varshith CSE-C", "Varshith CSE-C"));
    }

    [Fact]
    public void NamesFuzzyMatch_ToleratesGarbledOcrHeader()
    {
        Assert.True(WhatsAppFullWindowScreenOcr.NamesFuzzyMatch("Varshith CSE-C", "Varshflh CSC-C"));
        Assert.True(WhatsAppFullWindowScreenOcr.NamesFuzzyMatch("Greeshmitha Cse", "Greeshmqha CsE"));
    }

    [Fact]
    public void ShowsClearlyDifferentChat_ReturnsFalseWhenSearchBarStillHasTypedName()
    {
        var snap = Snapshot(
            """
            Chats
            Varshith CSE-C
            Groups in common
            Varshflh CSC-C
            Type a message
            """,
            Line("Varshith CSE-C", 80, 120, 180, 22),
            Line("Varshflh CSC-C", 520, 36, 160, 24),
            Line("Type a message", 520, 740, 180, 22));

        Assert.False(WhatsAppFullWindowScreenOcr.ShowsClearlyDifferentChat(snap, "Varshith CSE-C"));
        Assert.True(WhatsAppFullWindowScreenOcr.ConfirmsTargetConversation(snap, "Varshith CSE-C"));
    }

    [Fact]
    public void ShowsClearlyDifferentChat_ReturnsFalseWhenGarbledHeaderMatchesViaOcrTolerance()
    {
        var snap = Snapshot(
            """
            Chats
            Greeshmitha Cse
            Greeshmqha CsE
            Type a message
            """,
            Line("Greeshmitha Cse", 80, 130, 200, 22),
            Line("Greeshmqha CsE", 520, 36, 180, 24),
            Line("Type a message", 520, 740, 180, 22));

        Assert.False(WhatsAppFullWindowScreenOcr.ShowsClearlyDifferentChat(snap, "Greeshmitha Cse"));
    }

    [Fact]
    public void ConfirmsTargetConversation_AcceptsGarbledHeaderWithoutComposePlaceholder()
    {
        var snap = Snapshot(
            """
            Chats
            Varshflh CSC-C
            yesterday
            """,
            Line("Varshflh CSC-C", 520, 36, 160, 24));

        Assert.True(WhatsAppFullWindowScreenOcr.ConfirmsTargetConversation(snap, "Varshith CSE-C"));
    }

    [Fact]
    public void ConfirmsTargetConversation_AcceptsGarbledHeaderWithUiaComposeReady()
    {
        var snap = Snapshot(
            """
            Chats
            Greeshmqha CsE
            online
            """,
            Line("Greeshmqha CsE", 520, 36, 180, 24));

        Assert.True(WhatsAppFullWindowScreenOcr.ConfirmsTargetConversation(snap, "Greeshmitha Cse", composeReady: true));
    }

    [Fact]
    public void LooksLikeChatListWithoutConversation_TrueWhenUserClosedChatToList()
    {
        var snap = Snapshot(
            """
            Chats
            All
            Varshith CSE-C
            Pravallika
            Yesterday
            """,
            Line("Varshith CSE-C", 80, 140, 160, 22),
            Line("Pravallika", 80, 200, 120, 22));

        Assert.True(WhatsAppFullWindowScreenOcr.LooksLikeChatListWithoutConversation(snap));
        Assert.False(WhatsAppFullWindowScreenOcr.ConfirmsTargetConversation(snap, "Varshith CSE-C"));
    }

    [Fact]
    public void LooksLikeChatListWithoutConversation_FalseWhenTargetConversationOpen()
    {
        var snap = Snapshot(
            """
            Chats
            Varshith CSE-C
            Varshflh CSC-C
            Type a message
            """,
            Line("Varshith CSE-C", 80, 120, 160, 22),
            Line("Varshflh CSC-C", 520, 36, 160, 24),
            Line("Type a message", 520, 740, 180, 22));

        Assert.False(WhatsAppFullWindowScreenOcr.LooksLikeChatListWithoutConversation(snap));
        Assert.True(WhatsAppFullWindowScreenOcr.ConfirmsTargetConversation(snap, "Varshith CSE-C"));
    }

    [Theory]
    [InlineData(true, false, false)]  // chat list only → reopen
    [InlineData(false, true, true)]   // garbled header open → paste
    [InlineData(false, false, false)] // ambiguous, no compose → reopen
    public void LiveConversationReadyForPaste_MatchesSendDecisionMatrix(
        bool chatListOnly,
        bool conversationOpen,
        bool expectPaste)
    {
        WhatsAppFullWindowScreenOcr.Snapshot snap;
        string chatName;
        bool composeReady;

        if (chatListOnly)
        {
            snap = Snapshot(
                """
                Chats
                All
                Varshith CSE-C
                Pravallika
                """,
                Line("Varshith CSE-C", 80, 140, 160, 22));
            chatName = "Varshith CSE-C";
            composeReady = false;
        }
        else if (conversationOpen)
        {
            snap = Snapshot(
                """
                Chats
                Varshflh CSC-C
                yesterday
                """,
                Line("Varshflh CSC-C", 520, 36, 160, 24));
            chatName = "Varshith CSE-C";
            composeReady = false;
        }
        else
        {
            snap = Snapshot("Chats\nSome sidebar noise", Line("Chats", 80, 40, 60, 20));
            chatName = "Varshith CSE-C";
            composeReady = false;
        }

        Assert.Equal(expectPaste, WhatsAppFullWindowScreenOcr.LiveConversationReadyForPaste(snap, chatName, composeReady));
    }

    [Fact]
    public void LiveConversationReadyForPaste_AcceptsOpenContactWhenComposeReadyViaUia()
    {
        var snap = Snapshot(
            """
            Chats
            Greeshmqha CsE
            online
            """,
            Line("Greeshmqha CsE", 520, 36, 180, 24));

        Assert.True(WhatsAppFullWindowScreenOcr.LiveConversationReadyForPaste(snap, "Greeshmitha Cse", composeReady: true));
    }

    [Fact]
    public void LiveConversationReadyForPaste_RejectsClearlyDifferentChat()
    {
        var snap = Snapshot(
            """
            Chats
            Infosys
            Type a message
            """,
            Line("Infosys", 520, 36, 120, 24),
            Line("Type a message", 520, 740, 180, 22));

        Assert.False(WhatsAppFullWindowScreenOcr.LiveConversationReadyForPaste(snap, "Varshith CSE-C", composeReady: true));
    }

    /// <summary>
    /// Phase 2: sidebar-only name must not authorize paste when a different chat header is open.
    /// </summary>
    [Fact]
    public void DiagnoseLiveConversationReadyForPaste_FlagsSidebarOnlyFalsePositive()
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

        var diagnostic = WhatsAppFullWindowScreenOcr.DiagnoseLiveConversationReadyForPaste(
            snap, "Pravallika", composeReady: true);

        Assert.Contains("NameAppearsInSnapshot(sidebarOnly)", diagnostic.ConfirmReasons);
        Assert.DoesNotContain("RightPaneHeaderMatches", diagnostic.ConfirmReasons);
        Assert.Equal("Infosys", diagnostic.RightPaneHeaderLine);
        Assert.True(diagnostic.NameAnywhereInSnapshot);
        Assert.False(diagnostic.RightPaneHeaderMatches);
        Assert.True(diagnostic.ClearlyDifferent);
        Assert.False(diagnostic.ReadyForPaste);
        Assert.Contains("SidebarOnlyNameMatch", diagnostic.BlockReasons);
        Assert.Contains("ShowsClearlyDifferentChat", diagnostic.BlockReasons);
    }

    [Fact]
    public void LiveConversationReadyForPaste_Phase2Target_RejectsSidebarOnlyNameWithDifferentHeader()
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

        Assert.False(WhatsAppFullWindowScreenOcr.LiveConversationReadyForPaste(snap, "Pravallika", composeReady: true));
        Assert.True(WhatsAppFullWindowScreenOcr.ShowsClearlyDifferentChat(snap, "Pravallika"));
        Assert.False(WhatsAppFullWindowScreenOcr.ConfirmsTargetForPaste(snap, "Pravallika", composeReady: true));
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
