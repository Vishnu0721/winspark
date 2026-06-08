using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using WinSpark.Infrastructure.Services;

namespace WinSpark.Tests.Services;

public sealed class ApplicationNameFormatterTests
{
    private readonly ApplicationNameFormatter _formatter = new(new UwpPackageResolver(NullLogger<UwpPackageResolver>.Instance));

    [Theory]
    [InlineData("notepad.exe", null, "Notepad")]
    [InlineData("explorer.exe", "Home - File Explorer", "File Explorer")]
    [InlineData("ApplicationFrameHost.exe", "Calculator", "Calculator")]
    [InlineData("ApplicationFrameHost.exe", "Settings", "Settings")]
    [InlineData("ApplicationFrameHost.exe", "Photos", "Photos")]
    public void FormatFriendlyName_ResolvesKnownAndUwpNames(string processName, string? title, string expected)
    {
        _formatter.FormatFriendlyName(processName, title).Should().Be(expected);
    }
}
