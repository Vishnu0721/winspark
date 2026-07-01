using WinSpark.Domain.Models.Connectors;

namespace WinSpark.App.ViewModels;

public sealed class WhatsAppMonitorActivityViewModel
{
    public DateTime TimestampUtc { get; }
    public string TimeDisplay { get; }
    public string Category { get; }
    public string Message { get; }
    public string DisplayLine { get; }

    public WhatsAppMonitorActivityViewModel(WhatsAppMonitorActivityEntry entry)
    {
        TimestampUtc = entry.TimestampUtc;
        TimeDisplay = entry.TimestampUtc.ToLocalTime().ToString("HH:mm:ss");
        Category = entry.Category;
        Message = entry.Message;
        var body = string.IsNullOrWhiteSpace(entry.Category)
            ? entry.Message
            : $"[{entry.Category}] {entry.Message}";
        DisplayLine = $"{TimeDisplay}  {body}";
    }
}
