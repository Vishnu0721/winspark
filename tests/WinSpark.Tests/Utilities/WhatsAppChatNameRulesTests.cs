using WinSpark.Domain.Utilities;

namespace WinSpark.Tests.Utilities;

public sealed class WhatsAppChatNameRulesTests
{
    [Theory]
    [InlineData("winspark", "winspark")]
    [InlineData("Infosys", "infosys")]
    [InlineData("Novus Tech Group", "Novus Tech Gr")]
    [InlineData("novus club 2.0", "NOVUS CLUB - 2.0")]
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
    public void ChatNamesMatch_RejectsDifferentChatsWithSharedPrefix(string requested, string candidate)
    {
        Assert.False(WhatsAppChatNameRules.ChatNamesMatch(requested, candidate));
    }
}
