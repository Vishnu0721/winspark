using WinSpark.Domain.Models;

namespace WinSpark.Domain.Interfaces.Plugins;

public interface IEventProvider : IApplicationPlugin
{
    IReadOnlyList<string> ProvidedEventTypes { get; }
    Task<IReadOnlyList<BusEvent>> PollEventsAsync(CancellationToken cancellationToken = default);
}
