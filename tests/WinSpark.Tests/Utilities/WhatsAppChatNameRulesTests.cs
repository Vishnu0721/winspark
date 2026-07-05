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
    [InlineData("11:04 am")]
    [InlineData("Yesterday")]
    [InlineData("Chats")]
    public void IsPickableChatName_RejectsSidebarNoise(string name)
    {
        Assert.False(WhatsAppChatNameRules.IsPickableChatName(name));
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
