using WinSpark.Domain.Enums;
using WinSpark.Domain.Utilities;

namespace WinSpark.Tests.Utilities;

public sealed class ObservationActionRulesTests
{
    [Theory]
    [InlineData("New tab", false)]
    [InlineData("Google", true)]
    [InlineData("Inbox (12)", true)]
    public void IsInvokableControlLabel_FiltersNoise(string label, bool expected) =>
        Assert.Equal(expected, ObservationActionRules.IsInvokableControlLabel(label));

    [Fact]
    public void ExtractInvokeLabel_StripsUnreadSuffix() =>
        Assert.Equal("Inbox", ObservationActionRules.ExtractInvokeLabel("Inbox (12)"));

    [Fact]
    public void CollectQuickActions_PrefersNavigationAndActionsSections()
    {
        var sections = new List<(string SectionTitle, IReadOnlyList<string> Items)>
        {
            ("Navigation", ["Inbox", "Compose"]),
            ("Actions", ["New tab"]),
            ("Other visible labels", ["frontend", "Minimise"])
        };

        var actions = ObservationActionRules.CollectQuickActions(sections);

        Assert.Contains("Inbox", actions);
        Assert.Contains("Compose", actions);
        Assert.DoesNotContain("New tab", actions);
        Assert.DoesNotContain("Minimise", actions);
    }

    [Fact]
    public void CollectQuickActions_IncludesPageLabelsLikeFrontend()
    {
        var sections = new List<(string SectionTitle, IReadOnlyList<string> Items)>
        {
            ("Other visible labels", ["frontend", "Minimise"])
        };

        var actions = ObservationActionRules.CollectQuickActions(sections);

        Assert.Contains("frontend", actions);
        Assert.DoesNotContain("Minimise", actions);
    }

    [Theory]
    [InlineData("click on frontend", ObservationBrowserCommandKind.ClickPageElement, "frontend")]
    [InlineData("click frontend", ObservationBrowserCommandKind.ClickPageElement, "frontend")]
    [InlineData("weather today", ObservationBrowserCommandKind.Navigate, "weather today")]
    [InlineData("search cyclone", ObservationBrowserCommandKind.Navigate, "cyclone")]
    [InlineData("google.com", ObservationBrowserCommandKind.Navigate, "google.com")]
    [InlineData("open frontend", ObservationBrowserCommandKind.ClickPageElement, "frontend")]
    public void ParseBrowserCommand_DistinguishesClickFromSearch(
        string input,
        ObservationBrowserCommandKind expectedKind,
        string expectedTarget)
    {
        var command = ObservationActionRules.ParseBrowserCommand(input);

        Assert.Equal(expectedKind, command.Kind);
        Assert.Equal(expectedTarget, command.Target);
    }

    [Theory]
    [InlineData("Example - Google Chrome", true)]
    [InlineData("New tab", false)]
    [InlineData("https://example.com", false)]
    public void IsInvokableBrowserTab_FiltersChromeNoise(string title, bool expected) =>
        Assert.Equal(expected, ObservationActionRules.IsInvokableBrowserTab(title));
}
