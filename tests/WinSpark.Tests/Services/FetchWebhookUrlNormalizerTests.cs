using WinSpark.Domain.Models.Connectors;
using WinSpark.Domain.Utilities;

namespace WinSpark.Tests.Services;

public sealed class FetchWebhookUrlNormalizerTests
{
    [Fact]
    public void NormalizePollUrl_FixesPostPrefixAndInjectUrl()
    {
        var raw = "POST http://localhost:5001/api/inject/group-name";
        var fixedUrl = FetchWebhookUrlNormalizer.NormalizePollUrl(raw, "Infosys");
        Assert.Equal(FetchWebhookDefaults.MockUrlForGroup("Infosys"), fixedUrl);
    }

    [Fact]
    public void TryValidatePollUrl_RejectsInjectUrl()
    {
        var inject = FetchWebhookDefaults.MockInjectUrlForGroup("Infosys");
        Assert.False(FetchWebhookUrlNormalizer.TryValidatePollUrl(inject, out var error));
        Assert.Contains("inject", error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void TryValidatePollUrl_AcceptsWebhookUrl()
    {
        var poll = FetchWebhookDefaults.MockUrlForGroup("winspark");
        Assert.True(FetchWebhookUrlNormalizer.TryValidatePollUrl(poll, out _));
    }

    [Fact]
    public void NormalizePollUrl_ReplacesStaleLocalWebhookSlugWhenGroupChanges()
    {
        var stale = "http://localhost:5001/webhook/winspark";
        var fixedUrl = FetchWebhookUrlNormalizer.NormalizePollUrl(stale, "Infosys");
        Assert.Equal(FetchWebhookDefaults.MockUrlForGroup("Infosys"), fixedUrl);
    }
}
