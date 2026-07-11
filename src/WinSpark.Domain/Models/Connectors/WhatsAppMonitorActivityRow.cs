namespace WinSpark.Domain.Models.Connectors;

/// <summary>Structured activity-log row for UI layout (display only).</summary>
public sealed class WhatsAppMonitorActivityRow
{
    public string TimeDisplay { get; init; } = string.Empty;
    public string ChannelDisplay { get; init; } = "—";
    public string KindGlyph { get; init; } = "•";
    public string KindLabel { get; init; } = "INFO";
    public string DetailText { get; init; } = string.Empty;
    public string AccentColorHex { get; init; } = "#CBD5E1";
    public string DisplayLine { get; init; } = string.Empty;
}
