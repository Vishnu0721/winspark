using FluentAssertions;
using WinSpark.Domain.Utilities;

namespace WinSpark.Tests.Utilities;

public sealed class BrowserCaptureFormatterTests
{
    [Fact]
    public void Format_GmailTokens_ProducesStructuredNavigation()
    {
        var tokens = new[]
        {
            "Skip to content",
            "Using Gmail with screen readers",
            "Gmail",
            "Inbox",
            "543",
            "Starred",
            "Snoozed",
            "Sent",
            "Drafts",
            "Compose",
            "Labels"
        };

        var report = BrowserCaptureFormatter.Format(tokens, "Inbox (543) - Gmail", "mail.google.com");

        report.Headline.Should().Be("Inbox (543) - Gmail");
        report.Sections.Should().NotBeEmpty();

        var navigation = report.Sections.First(s => s.Title == "Navigation");
        navigation.Items.Should().Contain(i => i.StartsWith("Inbox (", StringComparison.OrdinalIgnoreCase));
        navigation.Items.Should().Contain("Starred");
        navigation.Items.Should().NotContain("Skip to content");
    }

    [Fact]
    public void Format_FiltersNoiseAndDigitsOnly()
    {
        var report = BrowserCaptureFormatter.Format(
            ["Skip to content", "99", "GitHub", "Pull requests"],
            "GitHub",
            "github.com");

        report.Sections.SelectMany(s => s.Items)
            .Should()
            .NotContain(i => i == "99" || i == "Skip to content");
    }
}
