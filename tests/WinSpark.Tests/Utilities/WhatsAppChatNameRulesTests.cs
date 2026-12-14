using WinSpark.Domain.Utilities;

namespace WinSpark.Tests.Utilities;

public sealed class WhatsAppChatNameRulesTests
{
    [Theory]
    [InlineData("Pravallika")]
    [InlineData("Novus Tech Group")]
    [InlineData("4-1 CSE-A 2023-27 GVP E&T (A)")]
    [InlineData("Varshith CSE-C")]
    public void IsPickableChatName_AcceptsRealContactTitles(string name)
    {
        Assert.True(WhatsAppChatNameRules.IsPickableChatName(name));
    }

    [Theory]
    [InlineData("v' doing")]
    [InlineData("✓✓ doing")]
    [InlineData("ok sir")]
    [InlineData("V https:jpmc.fa.oraclecloud.com")]
    public void IsPickableChatName_RejectsSidebarPreviewNoise(string name)
    {
        Assert.False(WhatsAppChatNameRules.IsPickableChatName(name));
    }

    [Fact]
    public void LooksLikeForeignWindowCapture_AllowsWhatsAppThreadWithHtmlMessages()
    {
        const string whatsAppWithCode =
            "Chats\nPravallika\nType a message\ninitial-scale-1\nExternal CSS <link\nCan you fix this?";
        Assert.True(WhatsAppOcrQualityHelper.HasWhatsAppWindowChrome(whatsAppWithCode));
        Assert.False(WhatsAppOcrQualityHelper.LooksLikeForeignWindowCapture(whatsAppWithCode));
    }

    [Fact]
    public void LooksLikeForeignWindowCapture_RejectsBrowserTabWithoutWhatsAppChrome()
    {
        const string browser =
            "initial-scale-1\nCSS\nExternal CSS <link\nHEADER <header> >My Student";
        Assert.False(WhatsAppOcrQualityHelper.HasWhatsAppWindowChrome(browser));
        Assert.True(WhatsAppOcrQualityHelper.LooksLikeForeignWindowCapture(browser));
    }

    [Fact]
    public void LooksLikeNonChatOcrDump_DetectsHtmlCssThreadCapture()
    {
        const string dump =
            "Pravallika\ninitial-scale-1\nCSS\nExternal CSS <link\nHEADER <header>";
        Assert.True(WhatsAppChatNameRules.LooksLikeNonChatOcrDump(dump));
        Assert.False(WhatsAppChatNameRules.LooksLikeNonChatOcrDump("Can we meet tomorrow?"));
    }

    [Theory]
    [InlineData("nfosys", "Infosys")]
    [InlineData("pravallika", "Pravallika")]
    public void NormalizePickableChatName_RecoversCommonOcrTypos(string input, string expected)
    {
        Assert.Equal(expected, WhatsAppChatNameRules.NormalizePickableChatName(input));
    }

    [Theory]
    [InlineData("Novus Tech Gr", "Novus Tech Group", "Novus Tech Group")]
    [InlineData("Novus Tec...", "Novus Tech Group", "Novus Tech Group")]
    [InlineData("KTC JOBS ...", "KTC JOBS 2024", "KTC JOBS 2024")]
    [InlineData("Pravallika", "Pravallika", "Pravallika")]
    public void PreferLongerPickerLabel_KeepsFullSidebarTitle(string left, string right, string expected)
    {
        Assert.Equal(expected, WhatsAppChatNameRules.PreferLongerPickerLabel(left, right));
        Assert.Equal(expected, WhatsAppChatNameRules.PreferLongerPickerLabel(right, left));
    }

    [Theory]
    [InlineData("Novus Tech Gr", "Novus Tech Group")]
    [InlineData("KTC JOBS", "KTC JOBS 2024")]
    public void PickerLabelsReferToSameChat_RecognizesTruncatedSidebarTitles(string shorter, string longer)
    {
        Assert.True(WhatsAppChatNameRules.PickerLabelsReferToSameChat(shorter, longer));
    }

    [Theory]
    [InlineData("11:04 am")]
    [InlineData("Yesterday")]
    [InlineData("Chats")]
    [InlineData("Q Search or start a new chat")]
    [InlineData("Search or start new chat")]
    [InlineData("S) WhatsApp")]
    [InlineData("(3) WhatsApp")]
    [InlineData("WhatsApp")]
    [InlineData("its Ok thank u")]
    public void IsPickableChatName_RejectsSidebarNoise(string name)
    {
        Assert.False(WhatsAppChatNameRules.IsPickableChatName(name));
    }

    [Theory]
    [InlineData("ntosys", "Infosys")]
    [InlineData("ravallika", "Pravallika")]
    [InlineData("Novus Tech Gr", "Novus Tech Group")]
    public void IsRedundantPickerLabel_DetectsOcrFragments(string candidate, string kept)
    {
        Assert.True(WhatsAppChatNameRules.IsRedundantPickerLabel(candidate, kept));
    }

    [Theory]
    [InlineData("Pravallika", "Varshith CSE-C")]
    [InlineData("Infosys", "Novus Tech Group")]
    public void IsRedundantPickerLabel_KeepsDistinctChats(string candidate, string kept)
    {
        Assert.False(WhatsAppChatNameRules.IsRedundantPickerLabel(candidate, kept));
    }

    [Theory]
    [InlineData("winspark", "winspark")]
    [InlineData("Infosys", "infosys")]
    [InlineData("Novus Tech Group", "Novus Tech Gr")]
    [InlineData("novus club 2.0", "NOVUS CLUB - 2.0")]
    [InlineData("Mujju", "Muju")]
    [InlineData("Mujju", "Muju 👬🤝")]
    public void ChatNamesMatch_AcceptsExactOrTruncatedSidebarLabel(string requested, string candidate)
    {
        Assert.True(WhatsAppChatNameRules.ChatNamesMatch(requested, candidate));
    }

    [Theory]
    [InlineData("Novus Tech Group", "NOVUS")]
    [InlineData("Novus Tech Group", "NOVUS CLUB -2.0")]
    [InlineData("Novus Tech Group", "Novus Club")]
    [InlineData("heloo", "Infosys")]
    [InlineData("winspark", "Infosys")]
    // Distinct real contacts differing only by an intentionally doubled vowel must
    // never be treated as the same chat (regression for the wrong-chat merge bug).
    [InlineData("Priya", "Priyaa")]
    [InlineData("Aman", "Amaan")]
    [InlineData("Sneha", "Snehaa")]
    // A bare 3-letter first name must not prefix-match an unrelated longer contact.
    [InlineData("Raj", "Raj Kumar Reddy")]
    public void ChatNamesMatch_RejectsDifferentChatsWithSharedPrefix(string requested, string candidate)
    {
        Assert.False(WhatsAppChatNameRules.ChatNamesMatch(requested, candidate));
    }

    // Regression: WhatsApp Desktop's raw window title is "(N) WhatsApp" (unread badge +
    // app name, no chat open) whenever there's an unread count — this must be recognized
    // as a generic app title, not misread as a real, distinct contact/group name (the bug
    // that caused "A different chat is open ('(1) WhatsApp')" false failures).
    [Theory]
    [InlineData("(1) WhatsApp")]
    [InlineData("(12) WhatsApp")]
    [InlineData("(99+) WhatsApp")]
    [InlineData("WhatsApp")]
    public void IsSystemOrListViewTitle_RecognizesUnreadBadgeAppTitle(string title)
    {
        Assert.True(WhatsAppChatNameRules.IsSystemOrListViewTitle(title));
    }

    [Theory]
    [InlineData("Dr. Bharat Anna")]
    [InlineData("Varshith CSE-C")]
    public void IsSystemOrListViewTitle_AcceptsRealChatTitles(string title)
    {
        Assert.False(WhatsAppChatNameRules.IsSystemOrListViewTitle(title));
    }

    [Theory]
    [InlineData("Varshith CSE-C", "Varshflh CSC-C")]
    [InlineData("Greeshmitha Cse", "Greeshmqha CsE")]
    [InlineData("Pravallika", "Pravallika")]
    public void OcrLikelyMatches_AcceptsGarbledOcrHeaderTypos(string requested, string candidate)
    {
        Assert.True(WhatsAppChatNameRules.OcrLikelyMatches(requested, candidate));
    }

    [Theory]
    [InlineData("Priya", "Priyaa")]
    [InlineData("Aman", "Amaan")]
    [InlineData("Raj", "Raj Kumar Reddy")]
    [InlineData("heloo", "Infosys")]
    public void OcrLikelyMatches_RejectsDistinctContacts(string requested, string candidate)
    {
        Assert.False(WhatsAppChatNameRules.OcrLikelyMatches(requested, candidate));
    }
}
