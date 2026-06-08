using WinSpark.Domain.Models;

namespace WinSpark.Domain.Interfaces.EventBus;

public interface IEventBus
{
    Task PublishAsync(BusEvent busEvent, CancellationToken cancellationToken = default);
    IDisposable Subscribe(string? eventType, Func<BusEvent, CancellationToken, Task> handler);
    IDisposable SubscribeCategory(Enums.BusEventCategory category, Func<BusEvent, CancellationToken, Task> handler);
}
