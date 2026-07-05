using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using WinSpark.Domain.Interfaces.Automation;
using WinSpark.Domain.Interfaces.Engines;
using WinSpark.Domain.Models;
using WinSpark.Infrastructure.Connectors;

namespace WinSpark.Tests.Connectors;

public sealed class BrowserObservationServiceTests
{
    [Fact]
    public async Task ObserveWindowAsync_UsesTitleWhenUiaNotAttempted()
    {
        var discovery = new Mock<IWindowDiscoveryEngine>();
        discovery.Setup(d => d.CurrentSnapshot).Returns(new WindowDiscoverySnapshot
        {
            Windows =
            [
                new WindowInfo { ProcessName = "chrome", Title = "Example Domain - Google Chrome", Handle = 100 }
            ]
        });

        var service = new BrowserObservationService(
            discovery.Object,
            Mock.Of<IAutomationThreadManager>(),
            NullLogger<BrowserObservationService>.Instance);

        var result = await service.ObserveWindowAsync(
            100,
            "Example Domain - Google Chrome",
            "chrome.exe",
            attemptUiaRead: false);

        result.Success.Should().BeTrue();
        result.PageTitle.Should().Be("Example Domain");
        result.Domain.Should().Be("example.com");
        result.UrlSource.Should().Be("title");
        result.AttemptedUiaRead.Should().BeFalse();
    }

    [Fact]
    public async Task ObserveWindowAsync_RejectsNonBrowserProcess()
    {
        var service = new BrowserObservationService(
            Mock.Of<IWindowDiscoveryEngine>(),
            Mock.Of<IAutomationThreadManager>(),
            NullLogger<BrowserObservationService>.Instance);

        var result = await service.ObserveWindowAsync(1, "Notepad", "notepad", attemptUiaRead: false);

        result.Success.Should().BeFalse();
    }
}
