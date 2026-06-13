namespace WinSpark.Domain.Models.Connectors;

public sealed class ConnectorDiagnosticNode
{
    public string Name { get; init; } = string.Empty;
    public string ControlType { get; init; } = string.Empty;
    public string AutomationId { get; init; } = string.Empty;
    public string BoundingRectangle { get; init; } = string.Empty;
    public string SupportedPatterns { get; init; } = string.Empty;
    public string WindowTitle { get; init; } = string.Empty;
    public string SelectorJson { get; init; } = string.Empty;
    public IReadOnlyList<ConnectorDiagnosticNode> Children { get; init; } = [];
}
