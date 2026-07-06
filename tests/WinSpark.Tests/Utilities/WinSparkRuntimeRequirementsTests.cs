using WinSpark.Domain.Utilities;

namespace WinSpark.Tests.Utilities;

public sealed class WinSparkRuntimeRequirementsTests
{
    [Fact]
    public void MinimumWindowsBuild_MatchesTargetFramework()
    {
        Assert.Equal(19041, WinSparkRuntimeRequirements.MinimumWindowsBuild);
    }

    [Fact]
    public void IsSupportedWindowsVersion_OnTestRunnerWindows_ReturnsTrue()
    {
        if (!OperatingSystem.IsWindows())
            return;

        Assert.True(WinSparkRuntimeRequirements.IsSupportedWindowsVersion());
    }
}
