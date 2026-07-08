using WinSpark.Domain.Enums;

namespace WinSpark.Domain.Models.Connectors;

public sealed class ObservationBrowserCommand
{
    public ObservationBrowserCommandKind Kind { get; init; }
    public string Target { get; init; } = string.Empty;
}
