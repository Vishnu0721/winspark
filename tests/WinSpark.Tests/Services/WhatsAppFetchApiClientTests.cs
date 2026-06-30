using WinSpark.Domain.Models.Connectors;
using WinSpark.Infrastructure.Services.WhatsApp;

namespace WinSpark.Tests.Services;

public sealed class WhatsAppFetchApiClientTests
{
    [Theory]
    [InlineData("", false)]
    [InlineData("   ", false)]
    [InlineData("{\"message\":\"\"}", false)]
    [InlineData("{\"message\":null}", false)]
    [InlineData("Hello team", true)]
    [InlineData("{\"message\":\"Hello team\"}", true)]
    [InlineData("{\"id\":\"abc\",\"message\":\"Hello team\"}", true)]
    public void ParseBody_DetectsBlankOrMessage(string body, bool expectsMessage)
    {
        var result = WhatsAppFetchApiClient.ParseBody(body);        if (expectsMessage)
        {
            Assert.True(result.HasMessage);
            Assert.False(string.IsNullOrWhiteSpace(result.Message));
        }
        else
        {
            Assert.False(result.HasMessage);
        }
    }
}
