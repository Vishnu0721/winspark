using WinSpark.Domain.Utilities;

namespace WinSpark.Tests.Utilities;

public sealed class BrowserTitleRulesTests
{
    [Theory]
    [InlineData("Example Domain - Google Chrome", "chrome", "Example Domain", "example.com")]
    [InlineData("GitHub - Google Chrome", "chrome", "GitHub", "github.com")]
    [InlineData("Gmail - Google Chrome", "chrome", "Gmail", "mail.google.com")]
    [InlineData("https://github.com/winspark - Google Chrome", "chrome", "https://github.com/winspark", "github.com")]
    [InlineData("Example Domain - Microsoft Edge", "msedge", "Example Domain", "example.com")]
    [InlineData("Mozilla Firefox", "firefox", "Mozilla Firefox", "")]
    public void ParseTitle_ExtractsPageAndDomain(string title, string process, string expectedPage, string expectedDomain)
    {
        var (page, domain, browserName) = BrowserTitleRules.ParseTitle(title, process);

        Assert.Equal(expectedPage, page);
        Assert.Equal(expectedDomain, domain);
        Assert.False(string.IsNullOrWhiteSpace(browserName));
    }

    [Theory]
    [InlineData("https://example.com/path", "example.com")]
    [InlineData("example.com", "example.com")]
    [InlineData("not a url", null)]
    public void ExtractHost_ParsesHosts(string input, string? expected)
    {
        Assert.Equal(expected, BrowserTitleRules.ExtractHost(input));
    }

    [Theory]
    [InlineData("https://bank.example.com", true)]
    [InlineData("github.com", false)]
    [InlineData("Sign in - Google Accounts", true)]
    public void IsSensitiveDomain_DetectsKeywords(string value, bool expected)
    {
        Assert.Equal(expected, BrowserTitleRules.IsSensitiveDomain(value));
    }

    [Fact]
    public void BuildSummary_IncludesSource()
    {
        var summary = BrowserTitleRules.BuildSummary("Chrome", "GitHub", "github.com", "uia");
        Assert.Contains("GitHub", summary);
        Assert.Contains("github.com", summary);
        Assert.Contains("address bar", summary);
    }
}
