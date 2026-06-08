namespace WinSpark.Domain.Models;

public sealed class WindowDiscoverySnapshot
{
    public IReadOnlyList<WindowInfo> Windows { get; init; } = Array.Empty<WindowInfo>();
    public WindowInfo? ActiveWindow { get; init; }
    public DateTime CapturedAtUtc { get; init; }
    public TimeSpan DiscoveryDuration { get; init; }
}
