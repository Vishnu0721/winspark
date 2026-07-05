using WinSpark.Domain.Utilities;

namespace WinSpark.Tests.Utilities;

public sealed class BrowserProcessRulesTests
{
    [Theory]
    [InlineData("chrome", true)]
    [InlineData("chrome.exe", true)]
    [InlineData("CHROME.EXE", true)]
    [InlineData("msedge.exe", true)]
    [InlineData("firefox.exe", true)]
    [InlineData("Cursor.exe", false)]
    [InlineData("WhatsApp.exe", false)]
    public void IsSupportedBrowser_NormalizesExeSuffix(string processName, bool expected)
    {
        Assert.Equal(expected, BrowserProcessRules.IsSupportedBrowser(processName));
    }

    [Theory]
    [InlineData("chrome.exe", "Chrome")]
    [InlineData("msedge.exe", "Edge")]
    [InlineData("firefox.exe", "Firefox")]
    public void ResolveBrowserDisplayName_NormalizesExeSuffix(string processName, string expected)
    {
        Assert.Equal(expected, BrowserProcessRules.ResolveBrowserDisplayName(processName));
    }
}
