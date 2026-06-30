using WinSpark.Domain.Utilities;

namespace WinSpark.Tests.Connectors;

public sealed class WhatsAppMessagePreviewFilterTests
{
    [Theory]
    [InlineData("its Ok thank u", true)]
    [InlineData("Pravallika", false)]
    [InlineData("KTC JOBS", false)]
    [InlineData("Danini peti Work chai", true)]
    public void IsLikelyMessagePreview_DetectsPreviewLines(string text, bool expected)
    {
        Assert.Equal(expected, WhatsAppChatNameRules.IsLikelyMessagePreview(text));
    }

    [Fact]
    public void IsLikelyChatName_RejectsMessagePreviewAsChatName()
    {
        Assert.False(WhatsAppChatNameRules.IsLikelyChatName("its Ok thank u"));
    }
}
