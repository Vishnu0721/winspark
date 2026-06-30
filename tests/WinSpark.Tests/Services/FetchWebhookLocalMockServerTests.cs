using System.Net.Http;
using Microsoft.Extensions.Logging.Abstractions;
using WinSpark.Domain.Models.Connectors;
using WinSpark.Infrastructure.Services.WhatsApp;

namespace WinSpark.Tests.Services;

public sealed class FetchWebhookLocalMockServerTests : IDisposable
{
    private readonly WhatsAppFetchLocalMockServer _server =
        new(NullLogger<WhatsAppFetchLocalMockServer>.Instance);
    private readonly int _port = 5900 + Random.Shared.Next(200);

    [Fact]
    public async Task Mock_ServesMessageOnceThenReturnsBlank()
    {
        _server.EnsureStarted(_port);
        _server.InjectMessage("Infosys", "test payload");

        using var client = new HttpClient { BaseAddress = new Uri(_server.BaseUrl) };

        var first = await client.GetStringAsync("Infosys");
        Assert.Contains("test payload", first, StringComparison.Ordinal);

        var second = await client.GetStringAsync("Infosys");
        Assert.True(string.IsNullOrWhiteSpace(second));
    }

    [Fact]
    public async Task Mock_SharedInject_RoundRobinsAcrossConfiguredGroups()
    {
        _server.ConfigureRoundRobinGroups(["Infosys", "winspark"]);
        _server.EnsureStarted(_port);
        using var client = new HttpClient { BaseAddress = new Uri($"http://localhost:{_port}/") };

        var first = await client.PostAsync("api/inject", new StringContent("msg-one"));
        first.EnsureSuccessStatusCode();
        var second = await client.PostAsync("api/inject", new StringContent("msg-two"));
        second.EnsureSuccessStatusCode();
        var third = await client.PostAsync("api/inject", new StringContent("msg-three"));
        third.EnsureSuccessStatusCode();

        Assert.Equal(2, _server.GetQueuedCount("Infosys"));
        Assert.Equal(1, _server.GetQueuedCount("winspark"));

        var infosysBody = await client.GetStringAsync("webhook/Infosys");
        var winsparkBody = await client.GetStringAsync("webhook/winspark");
        var infosysAgain = await client.GetStringAsync("webhook/Infosys");

        Assert.Contains("msg-one", infosysBody, StringComparison.Ordinal);
        Assert.Contains("msg-two", winsparkBody, StringComparison.Ordinal);
        Assert.Contains("msg-three", infosysAgain, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Mock_PerGroupInject_Unchanged()
    {
        _server.EnsureStarted(_port);
        using var client = new HttpClient { BaseAddress = new Uri($"http://localhost:{_port}/") };

        var post = await client.PostAsync("api/inject/TestGroup", new StringContent("hello from inject"));
        post.EnsureSuccessStatusCode();

        var body = await client.GetStringAsync("webhook/TestGroup");
        Assert.Contains("hello from inject", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Mock_QueuesMultipleMessages()
    {
        _server.EnsureStarted(_port);
        _server.InjectMessage("winspark", "one");
        _server.InjectMessage("winspark", "two");

        using var client = new HttpClient { BaseAddress = new Uri(_server.BaseUrl) };
        var first = await client.GetStringAsync("winspark");
        var second = await client.GetStringAsync("winspark");
        Assert.Contains("one", first, StringComparison.Ordinal);
        Assert.Contains("two", second, StringComparison.Ordinal);
    }

    public void Dispose() => _server.Dispose();
}
