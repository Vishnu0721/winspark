using WinSpark.Domain.Enums;

namespace WinSpark.Domain.Models;

public sealed class WindowActionRequest
{
    public long WindowHandle { get; init; }
    public WindowActionKind Action { get; init; }
    public int? X { get; init; }
    public int? Y { get; init; }
    public int? Width { get; init; }
    public int? Height { get; init; }
}
