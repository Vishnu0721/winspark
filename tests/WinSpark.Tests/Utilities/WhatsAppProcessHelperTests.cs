using WinSpark.Domain.Utilities;

namespace WinSpark.Tests.Utilities;

public sealed class WhatsAppProcessHelperTests
{
    [Theory]
    [InlineData("WhatsApp.exe", true)]
    [InlineData("WhatsApp.Root", true)]
    [InlineData("msedgewebview2.exe", false)]
    [InlineData("chrome.exe", false)]
    public void IsDesktopProcessName_RecognizesStoreAndStandaloneBuilds(string processName, bool expected)
    {
        Assert.Equal(expected, WhatsAppProcessHelper.IsDesktopProcessName(processName));
    }
}
