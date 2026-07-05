using WinSpark.Infrastructure.Connectors.WhatsApp;

namespace WinSpark.Tests.Connectors;

/// <summary>
/// Layout regions use relative coordinates so sidebar OCR/clicks work across resolutions and DPI.
/// </summary>
public sealed class WhatsAppPortableLayoutTests
{
    [Theory]
    [InlineData(1280, 720)]
    [InlineData(1366, 768)]
    [InlineData(1536, 864)]
    [InlineData(1920, 1080)]
    [InlineData(2560, 1440)]
    public void ChatListRegion_StaysInLeftSidebarAtCommonResolutions(int width, int height)
    {
        var layout = new WhatsAppVisualLayoutService();
        var chatList = layout.GetRegion(width, height, "ChatList");
        var nav = layout.GetRegion(width, height, "NavStrip");
        var search = layout.GetRegion(width, height, "SearchBox");

        Assert.InRange(chatList.X, 0, (int)(width * 0.35));
        Assert.True(chatList.Width >= 120);
        Assert.True(chatList.Height >= height / 2);
        Assert.True(nav.X + nav.Width <= chatList.X + 40);
        Assert.True(search.Y <= chatList.Y + 20);
        Assert.True(search.X >= nav.X);
    }

    [Theory]
    [InlineData(1280, 720)]
    [InlineData(1920, 1080)]
    public void ComposeAndHeaderRegions_StayInRightPane(int width, int height)
    {
        var layout = new WhatsAppVisualLayoutService();
        var compose = layout.GetRegion(width, height, "ComposeArea");
        var header = layout.GetRegion(width, height, "ChatHeader");

        Assert.True(compose.X >= width * 0.25);
        Assert.True(compose.Y >= height * 0.7);
        Assert.True(header.X >= width * 0.25);
        Assert.True(header.Height <= height * 0.15);
    }
}
