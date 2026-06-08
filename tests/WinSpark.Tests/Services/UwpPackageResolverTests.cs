using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using WinSpark.Infrastructure.Services;

namespace WinSpark.Tests.Services;

public sealed class UwpPackageResolverTests
{
    private readonly UwpPackageResolver _resolver = new(NullLogger<UwpPackageResolver>.Instance);

    [Theory]
    [InlineData("ApplicationFrameHost.exe", true)]
    [InlineData("applicationframehost", true)]
    [InlineData("CalculatorApp.exe", true)]
    [InlineData("notepad.exe", false)]
    public void IsUwpHostProcess_DetectsHosts(string processName, bool expected)
    {
        _resolver.IsUwpHostProcess(processName).Should().Be(expected);
    }

    [Theory]
    [InlineData("ApplicationFrameHost.exe", "Calculator", "Calculator")]
    [InlineData("ApplicationFrameHost.exe", "Settings", "Settings")]
    [InlineData("ApplicationFrameHost.exe", "Photos", "Photos")]
    [InlineData("ApplicationFrameHost.exe", "Clock", "Clock")]
    [InlineData("ApplicationFrameHost.exe", "PopupHost", null)]
    [InlineData("notepad.exe", "Untitled - Notepad", null)]
    public void ResolveDisplayName_UsesWindowTitle(string processName, string title, string? expected)
    {
        _resolver.ResolveDisplayName(processName, title).Should().Be(expected);
    }
}
