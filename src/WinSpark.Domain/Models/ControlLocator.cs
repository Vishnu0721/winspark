using WinSpark.Domain.Enums;

namespace WinSpark.Domain.Models;

public sealed record ControlLocator
{
    public long WindowHandle { get; init; }
    public string? Name { get; init; }
    public string? AutomationId { get; init; }
    public string? ClassName { get; init; }
    public ControlTypeKind? ControlType { get; init; }
    public int? Index { get; init; }
}
