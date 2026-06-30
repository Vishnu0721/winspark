using WinSpark.Domain.Utilities;

namespace WinSpark.Tests.Services;

public sealed class WhatsAppDraftMatchTests
{
    [Fact]
    public void DraftTextPresent_AcceptsPartialOcrComposeRead()
    {
        const string expected = "Got it! I'll take care of it.";
        const string detected = "it! I'll take care of it)";

        Assert.True(WhatsAppOcrQualityHelper.DraftTextPresent(detected, expected));
    }

    [Fact]
    public void DraftOverlapMatches_HandlesMissingPrefixFromOcr()
    {
        const string expected = "Got it! I'll take care of it.";
        const string detected = "it! I'll take care of it)";

        Assert.True(WhatsAppOcrQualityHelper.DraftOverlapMatches(expected, detected, 0.55));
    }

    [Fact]
    public void DraftTextPresent_AcceptsClipboardReadBackFromCompose()
    {
        const string expected = "Alright, Ember Ginger gets a solid 8/10!";
        const string readBack = "Alright, Ember Ginger gets a solid 8/10! Cozy hug vibes";

        Assert.True(WhatsAppOcrQualityHelper.DraftTextPresent(readBack, expected));
    }

    [Fact]
    public void DraftTextPresent_RejectsUnrelatedComposeText()
    {
        Assert.False(WhatsAppOcrQualityHelper.DraftTextPresent("hello there", "Got it! I'll take care of it."));
    }

    [Fact]
    public void LooksLikeChatListClipboard_DetectsSidebarTimestamps()
    {
        const string chatList = """
            Chats
            Friday
            Saturday
            10:23 pm
            10:23 pm
            1
            9:38 pm
            Yesterday
            08/06/2026
            """;

        Assert.True(WhatsAppOcrQualityHelper.LooksLikeChatListClipboard(chatList));
    }

    [Fact]
    public void LooksLikeChatListClipboard_RejectsNormalReply()
    {
        Assert.False(WhatsAppOcrQualityHelper.LooksLikeChatListClipboard("Thanks! I'll check and get back to you."));
    }

    [Fact]
    public void LooksLikeEmptyConversationPanel_DetectsWelcomeScreen()
    {
        Assert.True(WhatsAppOcrQualityHelper.LooksLikeEmptyConversationPanel("Send document\nAdd contact\nAsk Meta AI"));
    }

    [Fact]
    public void LooksLikeMessageSelectionBar_DetectsMultiSelectToolbar()
    {
        Assert.True(WhatsAppOcrQualityHelper.LooksLikeMessageSelectionBar("0 selected"));
        Assert.True(WhatsAppOcrQualityHelper.LooksLikeMessageSelectionBar("2 selected"));
        Assert.False(WhatsAppOcrQualityHelper.LooksLikeMessageSelectionBar("Type a message"));
    }
}
