using FluentAssertions;
using WinSpark.Domain.Enums;
using WinSpark.Domain.Utilities;

namespace WinSpark.Tests.Utilities;

public sealed class AppCaptureFormatterTests
{
    [Fact]
    public void Format_ExplorerTokens_ProducesNavigationSection()
    {
        var report = AppCaptureFormatter.Format(
            AppObservationKind.Explorer,
            ["Quick access", "Downloads", "Documents", "Desktop", "Ribbon"],
            @"C:\Users\Downloads",
            @"C:\Users\Downloads");

        report.Sections.Should().Contain(s => s.Title == "Navigation");
        report.Sections.SelectMany(s => s.Items)
            .Should()
            .Contain("Downloads")
            .And.NotContain("Ribbon");
    }

    [Fact]
    public void Format_CursorTokens_ProducesEditorNavigation()
    {
        var report = AppCaptureFormatter.Format(
            AppObservationKind.Cursor,
            ["Explorer", "Search", "Source Control", "package-winspark.ps1"],
            "package-winspark.ps1",
            "winspark");

        var navigation = report.Sections.First(s => s.Title == "Navigation");
        navigation.Items.Should().Contain("Explorer");
        navigation.Items.Should().Contain("Source Control");
    }
}
