using WinSpark.Domain.Enums;
using WinSpark.Domain.Utilities;

namespace WinSpark.Tests.Utilities;

public sealed class AppObservationRulesTests
{
    [Theory]
    [InlineData("OUTLOOK.EXE", "Inbox - Outlook", AppObservationKind.Outlook)]
    [InlineData("explorer", "Downloads", AppObservationKind.Explorer)]
    [InlineData("explorer", "Program Manager", AppObservationKind.None)]
    [InlineData("Cursor", "MainViewModel.cs - winspark - Cursor", AppObservationKind.Cursor)]
    [InlineData("Code", "README.md - project - Visual Studio Code", AppObservationKind.VsCode)]
    [InlineData("notepad", "notes.txt - Notepad", AppObservationKind.Notepad)]
    [InlineData("chrome", "Inbox - Google Chrome", AppObservationKind.None)]
    [InlineData("WhatsApp", "(4) WhatsApp", AppObservationKind.None)]
    public void ResolveKind_DetectsSupportedDesktopApps(
        string processName,
        string windowTitle,
        AppObservationKind expected)
    {
        Assert.Equal(expected, AppObservationRules.ResolveKind(processName, windowTitle));
    }

    [Theory]
    [InlineData("OUTLOOK.EXE", "Inbox - Outlook", true)]
    [InlineData("chrome", "Inbox - Google Chrome", false)]
    [InlineData("WhatsApp", "(4) WhatsApp", false)]
    public void IsObservationTarget_ExcludesWhatsAppAndBrowser(
        string processName,
        string windowTitle,
        bool expected)
    {
        Assert.Equal(expected, AppObservationRules.IsObservationTarget(processName, windowTitle));
    }
}
