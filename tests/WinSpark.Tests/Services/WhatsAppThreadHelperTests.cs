using WinSpark.Domain.Models.AI;
using WinSpark.Domain.Utilities;

namespace WinSpark.Tests.Services;

public sealed class WhatsAppThreadHelperTests
{
    [Fact]
    public void ToChatMessages_maps_incoming_to_user_and_outgoing_to_assistant()
    {
        var messages = new List<WhatsAppMessage>
        {
            new() { Text = "Hello", Sender = MessageSender.Contact },
            new() { Text = "Hi there!", Sender = MessageSender.Us },
            new() { Text = "Guess the lie", Sender = MessageSender.Contact }
        };

        var chat = WhatsAppThreadHelper.ToChatMessages(messages);

        Assert.Equal(3, chat.Count);
        Assert.Equal("user", chat[0].Role);
        Assert.Equal("assistant", chat[1].Role);
        Assert.Equal("user", chat[2].Role);
    }

    [Fact]
    public void ToChatMessages_preserves_order_and_limits_to_twenty()
    {
        var messages = Enumerable.Range(1, 25)
            .Select(i => new WhatsAppMessage { Text = $"msg{i}", Sender = MessageSender.Contact })
            .ToList();

        var chat = WhatsAppThreadHelper.ToChatMessages(messages);

        Assert.Equal(20, chat.Count);
        Assert.Equal("msg6", chat[0].Content);
        Assert.Equal("msg25", chat[^1].Content);
    }
}
