using WinSpark.Domain.Enums;
using WinSpark.Domain.Models.Connectors;

namespace WinSpark.Domain.Models.Connectors;

public sealed class AppWindowObservationResult
{
    public bool Success { get; init; }
    public AppObservationKind AppKind { get; init; }
    public string AppName { get; init; } = string.Empty;
    public string Headline { get; init; } = string.Empty;
    public string PrimaryValue { get; init; } = string.Empty;
    public string SecondaryValue { get; init; } = string.Empty;
    public string Summary { get; init; } = string.Empty;
    public string StatusMessage { get; init; } = string.Empty;
    public bool ActivatedWindow { get; init; }
    public BrowserCaptureReport? CaptureReport { get; init; }
}
