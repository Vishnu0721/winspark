using WinSpark.Domain.Models.Connectors;

namespace WinSpark.Domain.Interfaces.Services;

public interface IWhatsAppMonitorActivityService
{
    event EventHandler<WhatsAppMonitorActivityEntry>? EntryAdded;

    void Record(string chatName, string category, string message);

    IReadOnlyList<WhatsAppMonitorActivityEntry> GetRecent(string? chatName = null, int count = 100);
}
