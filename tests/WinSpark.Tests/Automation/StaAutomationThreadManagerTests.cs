using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using WinSpark.Infrastructure.Automation;

namespace WinSpark.Tests.Automation;

public sealed class StaAutomationThreadManagerTests : IDisposable
{
    private readonly StaAutomationThreadManager _manager = new(NullLogger<StaAutomationThreadManager>.Instance);

    [Fact]
    public async Task InvokeAsync_RunsOnStaThread()
    {
        var apartment = ApartmentState.Unknown;
        await _manager.InvokeAsync(() =>
        {
            apartment = Thread.CurrentThread.GetApartmentState();
            return true;
        });

        apartment.Should().Be(ApartmentState.STA);
    }

    [Fact]
    public async Task InvokeAsync_SerializesWork()
    {
        var order = new List<int>();
        var tasks = Enumerable.Range(1, 20).Select(i => _manager.InvokeAsync(() =>
        {
            order.Add(i);
            return i;
        }));

        await Task.WhenAll(tasks);
        order.Should().HaveCount(20);
    }

    [Fact]
    public void GetHealth_ReportsRunningStaThread()
    {
        var health = _manager.GetHealth();
        health.IsRunning.Should().BeTrue();
        health.ApartmentState.Should().Be(ApartmentState.STA);
    }

    public void Dispose() => _manager.Dispose();
}
