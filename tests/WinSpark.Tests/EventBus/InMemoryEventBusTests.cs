using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using WinSpark.Domain.Constants;
using WinSpark.Domain.Enums;
using WinSpark.Domain.Models;
using WinSpark.Infrastructure.EventBus;

namespace WinSpark.Tests.EventBus;

public sealed class InMemoryEventBusTests
{
    [Fact]
    public async Task PublishAsync_InvokesMatchingHandlers()
    {
        var bus = new InMemoryEventBus(NullLogger<InMemoryEventBus>.Instance);
        var received = 0;

        using var sub = bus.Subscribe(BusEventTypes.WindowOpened, (_, _) =>
        {
            Interlocked.Increment(ref received);
            return Task.CompletedTask;
        });

        await bus.PublishAsync(new BusEvent
        {
            EventType = BusEventTypes.WindowOpened,
            Category = BusEventCategory.Window,
            Source = "test"
        });

        received.Should().Be(1);
        bus.TotalPublished.Should().Be(1);
    }

    [Fact]
    public async Task PublishAsync_HandlerFailure_RecordsDeadLetter()
    {
        var bus = new InMemoryEventBus(NullLogger<InMemoryEventBus>.Instance);

        using var sub = bus.Subscribe(BusEventTypes.WindowOpened, (_, _) => throw new InvalidOperationException("boom"));

        await bus.PublishAsync(new BusEvent
        {
            EventType = BusEventTypes.WindowOpened,
            Category = BusEventCategory.Window,
            Source = "test"
        });

        bus.TotalHandlerFailures.Should().Be(1);
        bus.TotalDeadLetters.Should().Be(1);
        bus.RecentDeadLetters.Should().ContainSingle(d => d.ErrorMessage.Contains("boom"));
    }

    [Fact]
    public async Task PublishAsync_ManyEvents_TracksMetrics()
    {
        var bus = new InMemoryEventBus(NullLogger<InMemoryEventBus>.Instance);

        using var sub = bus.Subscribe(null, async (_, _) => await Task.Delay(5));

        for (var i = 0; i < 50; i++)
        {
            await bus.PublishAsync(new BusEvent
            {
                EventType = BusEventTypes.WindowOpened,
                Category = BusEventCategory.Window,
                Source = "perf"
            });
        }

        bus.TotalPublished.Should().Be(50);
        bus.AverageHandlerDurationMs.Should().BeGreaterThan(0);
    }
}
