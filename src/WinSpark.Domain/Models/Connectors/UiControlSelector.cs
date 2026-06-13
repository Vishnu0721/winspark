namespace WinSpark.Domain.Models.Connectors;

public sealed class UiControlSelector
{
    public string SelectorId { get; set; } = Guid.NewGuid().ToString("N");
    public string ConnectorId { get; set; } = string.Empty;
    public string Process { get; set; } = string.Empty;
    public string ControlType { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string AutomationId { get; set; } = string.Empty;
    public string ClassName { get; set; } = string.Empty;
    public double Confidence { get; set; }
    public DateTime? LastValidatedUtc { get; set; }
}

public sealed class SelectorTestResult
{
    public bool Found { get; init; }
    public double Confidence { get; init; }
    public string Message { get; init; } = string.Empty;
    public string? MatchedName { get; init; }
    public string? MatchedAutomationId { get; init; }
}
