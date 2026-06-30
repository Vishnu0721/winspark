using WinSpark.Domain.Utilities;

namespace WinSpark.Tests.Utilities;

public sealed class WhatsAppWindowTitlesTests
{
    [Theory]
    [InlineData("msedgewebview2.exe", "(7) WhatsApp", true)]
    [InlineData("msedgewebview2", "Pravallika - WhatsApp", true)]
    [InlineData("msedgewebview2.exe", "Google Chrome", false)]
    [InlineData("WhatsApp.exe", "WhatsApp", true)]
    [InlineData("notepad.exe", "Document - Notepad", false)]
    public void IsObservationTarget_DetectsWebViewHostedWhatsApp(
        string processName,
        string title,
        bool expected)
    {
        Assert.Equal(expected, WhatsAppWindowTitles.IsObservationTarget(processName, title));
    }

    [Fact]
    public void ScoreObservationWindow_PrefersWebViewOverRootShell()
    {
        var webView = WhatsAppWindowTitles.ScoreObservationWindow("msedgewebview2", "(7) WhatsApp");
        var rootShell = WhatsAppWindowTitles.ScoreObservationWindow("WhatsApp.Root", "WhatsApp");
        var openChat = WhatsAppWindowTitles.ScoreObservationWindow("msedgewebview2", "Alice - WhatsApp");

        Assert.True(webView > rootShell);
        Assert.True(openChat > webView);
    }

    [Theory]
    [InlineData("WhatsApp.Root", "WhatsApp", true)]
    [InlineData("msedgewebview2", "Alice - WhatsApp", false)]
    public void IsGenericShellTitle_DetectsRootShell(string processName, string title, bool expected)
    {
        Assert.Equal(expected, WhatsAppWindowTitles.IsGenericShellTitle(processName, title));
    }
}
