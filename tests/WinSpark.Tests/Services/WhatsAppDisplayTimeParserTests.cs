using WinSpark.Domain.Utilities;

namespace WinSpark.Tests.Services;

public sealed class WhatsAppDisplayTimeParserTests
{
    [Theory]
    [InlineData("7pm", 19 * 60)]
    [InlineData("7:00 pm", 19 * 60)]
    [InlineData("12:04 pm", 12 * 60 + 4)]
    [InlineData("10:45 am", 10 * 60 + 45)]
    public void TryParse_parses_whatsapp_display_times(string text, int expectedMinutes)
    {
        Assert.True(WhatsAppDisplayTimeParser.TryParse(text, out var minutes));
        Assert.Equal(expectedMinutes, minutes);
    }

    [Fact]
    public void IsIncomingNewerThanOutgoing_detects_newer_incoming_time()
    {
        Assert.True(WhatsAppDisplayTimeParser.IsIncomingNewerThanOutgoing("7:05 pm", "7:00 pm"));
        Assert.False(WhatsAppDisplayTimeParser.IsIncomingNewerThanOutgoing("6:30 pm", "7:00 pm"));
        Assert.True(WhatsAppDisplayTimeParser.IsIncomingNewerThanOutgoing("7:00 pm", "7:00 pm"));
    }
}
