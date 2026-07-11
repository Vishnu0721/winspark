using System.Net.Http;
using Microsoft.Extensions.Logging.Abstractions;
using WinSpark.Infrastructure.Services.WhatsApp;

namespace WinSpark.Tests.Services;

public sealed class FetchWebhookLocalMockServerTests : IDisposable
{
    private readonly WhatsAppFetchLocalMockServer _server =
        new(NullLogger<WhatsAppFetchLocalMockServer>.Instance);

    private int StartServer()
    {
        for (var attempt = 0; attempt < 10; attempt++)
        {
            var port = 5910 + Random.Shared.Next(180);
            _server.EnsureStarted(port);
            if (_server.IsListening)
                return port;
            _server.Stop();
        }

        throw new InvalidOperationException("Mock server could not bind a test port");
    }

    [Fact]
    public async Task Mock_ServesMessageOnceThenReturnsBlank()
    {
        var port = StartServer();
        _server.InjectMessage("Infosys", "test payload");

        using var client = new HttpClient { BaseAddress = new Uri($"http://localhost:{port}/") };

        var first = await client.GetStringAsync("webhook/Infosys");
        Assert.Contains("test payload", first, StringComparison.Ordinal);

        var second = await client.GetStringAsync("webhook/Infosys");
        Assert.True(string.IsNullOrWhiteSpace(second));
    }

    [Fact]
    public async Task Mock_SharedInject_RequiresPerChatPath()
    {
        var port = StartServer();
        using var client = new HttpClient { BaseAddress = new Uri($"http://localhost:{port}/") };

        var response = await client.PostAsync("api/inject", new StringContent("msg-one"));
        Assert.Equal(System.Net.HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Mock_PerGroupInject_QueuesOnlyThatChat()
    {
        var port = StartServer();
        using var client = new HttpClient { BaseAddress = new Uri($"http://localhost:{port}/") };

        var post = await client.PostAsync("api/inject/Infosys", new StringContent("msg-one"));
        post.EnsureSuccessStatusCode();
        var second = await client.PostAsync("api/inject/winspark", new StringContent("msg-two"));
        second.EnsureSuccessStatusCode();

        Assert.Equal(1, _server.GetQueuedCount("Infosys"));
        Assert.Equal(1, _server.GetQueuedCount("winspark"));

        var infosysBody = await client.GetStringAsync("webhook/Infosys");
        var winsparkBody = await client.GetStringAsync("webhook/winspark");

        Assert.Contains("msg-one", infosysBody, StringComparison.Ordinal);
        Assert.Contains("msg-two", winsparkBody, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Mock_PerGroupInject_Unchanged()
    {
        var port = StartServer();
        using var client = new HttpClient { BaseAddress = new Uri($"http://localhost:{port}/") };

        var post = await client.PostAsync("api/inject/TestGroup", new StringContent("hello from inject"));
        post.EnsureSuccessStatusCode();

        var body = await client.GetStringAsync("webhook/TestGroup");
        Assert.Contains("hello from inject", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Mock_QueuesMultipleMessages()
    {
        var port = StartServer();
        _server.InjectMessage("winspark", "one");
        _server.InjectMessage("winspark", "two");

        using var client = new HttpClient { BaseAddress = new Uri($"http://localhost:{port}/") };
        var first = await client.GetStringAsync("webhook/winspark");
        var second = await client.GetStringAsync("webhook/winspark");
        Assert.Contains("one", first, StringComparison.Ordinal);
        Assert.Contains("two", second, StringComparison.Ordinal);
    }

    public void Dispose() => _server.Dispose();
}
