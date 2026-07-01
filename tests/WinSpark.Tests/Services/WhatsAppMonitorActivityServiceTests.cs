using WinSpark.Domain.Models.Connectors;
using WinSpark.Infrastructure.Services.WhatsApp;

namespace WinSpark.Tests.Services;

public sealed class WhatsAppMonitorActivityServiceTests
{
    [Fact]
    public void Record_FiltersByChatName()
    {
        var service = new WhatsAppMonitorActivityService();
        service.Record("Infosys", "Poll", "No message");
        service.Record("Other", "Poll", "Other chat");
        service.Record(string.Empty, "Monitor", "Global");

        var filtered = service.GetRecent("Infosys", 10);
        Assert.Equal(2, filtered.Count);
        Assert.All(filtered, e =>
            Assert.True(
                e.ChatName.Equals("Infosys", StringComparison.OrdinalIgnoreCase) ||
                string.IsNullOrWhiteSpace(e.ChatName)));
    }

    [Fact]
    public void EntryAdded_RaisesEvent()
    {
        var service = new WhatsAppMonitorActivityService();
        WhatsAppMonitorActivityEntry? captured = null;
        service.EntryAdded += (_, e) => captured = e;

        service.Record("Test", "Verify", "OK");

        Assert.NotNull(captured);
        Assert.Equal("Test", captured!.ChatName);
        Assert.Equal("Verify", captured.Category);
    }
}
