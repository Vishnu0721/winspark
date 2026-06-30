using WinSpark.Infrastructure.Services.WhatsApp;

namespace WinSpark.Tests.Services;

public sealed class FetchWebhookResponseParserTests
{
    private readonly FetchWebhookResponseParser _parser = new();

    [Theory]
    [InlineData(200, "", false)]
    [InlineData(200, "   ", false)]
    [InlineData(204, "", false)]
    [InlineData(200, "Hello team", true)]
    [InlineData(200, "{\"message\":\"Hello\"}", true)]
    [InlineData(200, "{\"message\":\"\"}", false)]
    [InlineData(200, "{\"message\":null}", false)]
    [InlineData(200, "{\"text\":\"Hi\"}", true)]
    [InlineData(200, "{\"content\":\"Body\"}", true)]
    [InlineData(200, "{\"body\":\"Msg\"}", true)]
    [InlineData(200, "{\"msg\":\"Note\"}", true)]
    [InlineData(200, "{\"data\":{\"message\":\"Nested\"}}", true)]
    [InlineData(200, "{\"data\":\"plain\"}", true)]
    public void Parse_DetectsMessagePresence(int statusCode, string body, bool expectsMessage)
    {
        var result = _parser.Parse(statusCode, body);
        Assert.Equal(expectsMessage, result.HasMessage);
        if (expectsMessage)
            Assert.False(string.IsNullOrWhiteSpace(result.MessageText));
        else
            Assert.False(result.HasMessage);
    }

    [Fact]
    public void Parse_RecordsStrategyForPlainText()
    {
        var result = _parser.Parse(200, "hello");
        Assert.Equal("plain-text", result.ParseStrategy);
    }

    [Fact]
    public void Parse_RecordsStrategyForJsonMessageField()
    {
        var result = _parser.Parse(200, "{\"message\":\"x\"}");
        Assert.Contains("message", result.ParseStrategy, StringComparison.Ordinal);
    }
}
