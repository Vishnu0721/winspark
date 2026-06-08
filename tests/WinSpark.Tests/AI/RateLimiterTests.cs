using FluentAssertions;
using WinSpark.AI.Gateway;

namespace WinSpark.Tests.AI;

public sealed class RateLimiterTests
{
    [Fact]
    public void TryAcquire_EnforcesPerMinuteLimit()
    {
        var limiter = new RateLimiter();
        limiter.TryAcquire(2).Should().BeTrue();
        limiter.TryAcquire(2).Should().BeTrue();
        limiter.TryAcquire(2).Should().BeFalse();
    }
}
