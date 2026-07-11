using System.Windows.Media;
using WinSpark.Domain.Models.Connectors;
using WinSpark.Domain.Utilities;

namespace WinSpark.App.ViewModels;

public sealed class WhatsAppMonitorActivityViewModel
{
    public DateTime TimestampUtc { get; }
    public string TimeDisplay { get; }
    public string ChannelDisplay { get; }
    public string KindGlyph { get; }
    public string KindLabel { get; }
    public string DetailText { get; }
    public string DisplayLine { get; }
    public Brush KindAccentBrush { get; }

    public WhatsAppMonitorActivityViewModel(WhatsAppMonitorActivityEntry entry)
    {
        var row = WhatsAppMonitorActivityFormatter.FormatRow(entry);
        TimestampUtc = entry.TimestampUtc;
        TimeDisplay = row.TimeDisplay;
        ChannelDisplay = row.ChannelDisplay;
        KindGlyph = row.KindGlyph;
        KindLabel = row.KindLabel;
        DetailText = row.DetailText;
        DisplayLine = row.DisplayLine;
        KindAccentBrush = CreateBrush(row.AccentColorHex);
    }

    private static SolidColorBrush CreateBrush(string hex)
    {
        try
        {
            var brush = (SolidColorBrush)new BrushConverter().ConvertFromString(hex)!;
            brush.Freeze();
            return brush;
        }
        catch
        {
            var fallback = new SolidColorBrush(Color.FromRgb(0xCB, 0xD5, 0xE1));
            fallback.Freeze();
            return fallback;
        }
    }
}
