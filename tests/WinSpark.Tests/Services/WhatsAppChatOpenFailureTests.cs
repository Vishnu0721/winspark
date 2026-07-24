using WinSpark.Infrastructure.Connectors.WhatsApp;

namespace WinSpark.Tests.Services;

public sealed class WhatsAppChatOpenFailureTests
{
    [Fact]
    public void SearchFoundButThreadNotOpen_mentions_compose_not_scroll()
    {
        var message = WhatsAppChatOpenFailureMessages.SearchFoundButThreadNotOpen("Usha Cse");

        Assert.Contains("Usha Cse", message);
        Assert.Contains("conversation did not open", message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("scroll", message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void CouldNotOpenThread_suggests_refresh_picker()
    {
        var message = WhatsAppChatOpenFailureMessages.CouldNotOpenThread("Test Group");

        Assert.Contains("Refresh chats", message);
        Assert.Contains("Test Group", message);
    }

    [Fact]
    public void HeaderOcrUnreadable_mentions_dark_theme()
    {
        var message = WhatsAppChatOpenFailureMessages.HeaderOcrUnreadable("Pravallika");

        Assert.Contains("Pravallika", message);
        Assert.Contains("header OCR", message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Dark theme", message, StringComparison.OrdinalIgnoreCase);
    }
}
