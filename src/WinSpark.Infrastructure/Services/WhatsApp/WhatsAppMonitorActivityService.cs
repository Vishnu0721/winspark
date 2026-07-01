using System.Collections.Concurrent;
using WinSpark.Domain.Interfaces.Services;
using WinSpark.Domain.Models.Connectors;

namespace WinSpark.Infrastructure.Services.WhatsApp;

public sealed class WhatsAppMonitorActivityService : IWhatsAppMonitorActivityService
{
    private const int MaxEntries = 500;
    private readonly ConcurrentQueue<WhatsAppMonitorActivityEntry> _entries = new();

    public event EventHandler<WhatsAppMonitorActivityEntry>? EntryAdded;

    public void Record(string chatName, string category, string message)
    {
        var entry = new WhatsAppMonitorActivityEntry
        {
            TimestampUtc = DateTime.UtcNow,
            ChatName = chatName?.Trim() ?? string.Empty,
            Category = category?.Trim() ?? string.Empty,
            Message = message?.Trim() ?? string.Empty
        };

        _entries.Enqueue(entry);
        while (_entries.Count > MaxEntries && _entries.TryDequeue(out _))
        {
        }

        EntryAdded?.Invoke(this, entry);
    }

    public IReadOnlyList<WhatsAppMonitorActivityEntry> GetRecent(string? chatName = null, int count = 100)
    {
        var items = _entries.ToArray().AsEnumerable();
        if (!string.IsNullOrWhiteSpace(chatName))
        {
            items = items.Where(e =>
                e.ChatName.Equals(chatName, StringComparison.OrdinalIgnoreCase) ||
                string.IsNullOrWhiteSpace(e.ChatName));
        }

        return items
            .OrderByDescending(e => e.TimestampUtc)
            .Take(Math.Max(1, count))
            .ToList();
    }
}
