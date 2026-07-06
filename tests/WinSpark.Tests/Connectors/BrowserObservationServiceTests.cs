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
                new WindowInfo { ProcessName = "chrome.exe", Title = "Example Domain - Google Chrome", Handle = 100 }
            ]
        });

        var service = CreateService(discovery.Object);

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
        var service = CreateService(Mock.Of<IWindowDiscoveryEngine>());

        var result = await service.ObserveWindowAsync(1, "Notepad", "notepad.exe", attemptUiaRead: false);

        result.Success.Should().BeFalse();
    }

    private static BrowserObservationService CreateService(IWindowDiscoveryEngine discovery) =>
        new(
            discovery,
            Mock.Of<IWindowActionService>(),
            Mock.Of<IAutomationThreadManager>(),
            NullLogger<BrowserObservationService>.Instance);
}
