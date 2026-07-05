using WinSpark.Domain.Utilities;

namespace WinSpark.Tests.ViewModels;

public sealed class WindowObservationSelectionTests
{
    [Theory]
    [InlineData("WhatsApp", "(4) WhatsApp", true)]
    [InlineData("msedgewebview2", "Msedgewebview2 - (4) WhatsApp", true)]
    [InlineData("winSpark", "winSpark - Windows Observation Platform", false)]
    [InlineData("chrome", "Inbox - Google Chrome", false)]
    [InlineData("Cursor", "WhatsAppOcrMessageExtractor.cs - winspark - Cursor", false)]
    public void IsObservationTarget_DetectsWhatsAppByProcessOrTitle(
        string processName,
        string windowTitle,
        bool expected)
    {
        Assert.Equal(expected, WhatsAppWindowTitles.IsObservationTarget(processName, windowTitle));
    }

    [Theory]
    [InlineData("chrome.exe", "Inbox - Google Chrome", true)]
    [InlineData("msedgewebview2", "Msedgewebview2 - (4) WhatsApp", false)]
    [InlineData("chrome", "(4) WhatsApp", false)]
    [InlineData("Cursor", "winspark - Cursor", false)]
    [InlineData("", "Example - Google Chrome", true)]
    [InlineData("unknown.exe", "React tutorial - Google Chrome", true)]
    public void IsBrowserObservationTarget_DetectsSupportedBrowsers(string processName, string windowTitle, bool expected)
    {
        Assert.Equal(expected, BrowserObservationRules.IsObservationTarget(processName, windowTitle));
    }
}
