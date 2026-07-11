using WinSpark.Domain.Models.Connectors;
using WinSpark.Domain.Utilities;

namespace WinSpark.Tests.Utilities;

public sealed class WhatsAppMonitorActivityFormatterTests
{
    [Fact]
    public void FormatRow_StructuresSendSuccess()
    {
        var row = WhatsAppMonitorActivityFormatter.FormatRow(new WhatsAppMonitorActivityEntry
        {
            ChatName = "Pravallika",
            Category = "Send",
            Message = "Delivered and verified in chat"
        });

        Assert.Equal("Pravallika", row.ChannelDisplay);
        Assert.Equal("✓", row.KindGlyph);
        Assert.Equal("SEND", row.KindLabel);
        Assert.Equal("Delivered and verified in chat", row.DetailText);
        Assert.Equal("#4ADE80", row.AccentColorHex);
    }

    [Fact]
    public void FormatRow_StructuresEmptyPoll()
    {
        var row = WhatsAppMonitorActivityFormatter.FormatRow(new WhatsAppMonitorActivityEntry
        {
            ChatName = "Reserve Bank of India",
            Category = "Poll",
            Message = "No message (HTTP OK, empty body)"
        });

        Assert.Equal("Reserve Bank of India", row.ChannelDisplay);
        Assert.Equal("○", row.KindGlyph);
        Assert.Equal("POLL", row.KindLabel);
        Assert.Contains("No message", row.DetailText);
    }

    [Fact]
    public void FormatRow_UsesDashForGlobalMonitorEvents()
    {
        var row = WhatsAppMonitorActivityFormatter.FormatRow(new WhatsAppMonitorActivityEntry
        {
            ChatName = string.Empty,
            Category = "Monitor",
            Message = "Automation disabled"
        });

        Assert.Equal("—", row.ChannelDisplay);
        Assert.Equal("MONITOR", row.KindLabel);
    }

    [Fact]
    public void IsVerifyOrSendEntry_IncludesVerifySendAndMessageOnly()
    {
        Assert.True(WhatsAppMonitorActivityFormatter.IsVerifyOrSendEntry(new WhatsAppMonitorActivityEntry
        {
            Category = "Verify chat",
            Message = "Compose ready"
        }));
        Assert.True(WhatsAppMonitorActivityFormatter.IsVerifyOrSendEntry(new WhatsAppMonitorActivityEntry
        {
            Category = "Send",
            Message = "Delivered"
        }));
        Assert.True(WhatsAppMonitorActivityFormatter.IsVerifyOrSendEntry(new WhatsAppMonitorActivityEntry
        {
            Category = "Message",
            Message = "Received"
        }));
        Assert.False(WhatsAppMonitorActivityFormatter.IsVerifyOrSendEntry(new WhatsAppMonitorActivityEntry
        {
            Category = "Poll",
            Message = "No message (HTTP OK, empty body)"
        }));
    }

    [Fact]
    public void FormatDisplayLine_UsesColumnLayout()
    {
        var line = WhatsAppMonitorActivityFormatter.FormatDisplayLine(new WhatsAppMonitorActivityEntry
        {
            ChatName = "Infosys",
            Category = "Send",
            Message = "Delivered"
        });

        Assert.Contains("Infosys", line);
        Assert.Contains("✓", line);
        Assert.Contains("SEND", line);
        Assert.Contains("Delivered", line);
    }
}
