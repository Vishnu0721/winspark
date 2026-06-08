using WinSpark.Domain.Enums;

namespace WinSpark.Domain.Models;

public sealed class UiControlInfo
{
    public string Name { get; init; } = string.Empty;
    public string AutomationId { get; init; } = string.Empty;
    public string ClassName { get; init; } = string.Empty;
    public ControlTypeKind ControlType { get; init; }
    public string? Value { get; init; }
    public string? HelpText { get; init; }
    public bool IsEnabled { get; init; }
    public bool IsOffscreen { get; init; }
    public IReadOnlyList<UiControlInfo> Children { get; init; } = Array.Empty<UiControlInfo>();
}
