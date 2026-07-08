namespace WinSpark.Domain.Models.Connectors;

public sealed class BrowserObservationResult
{
    public bool Success { get; init; }
    public string BrowserName { get; init; } = "Browser";
    public string PageTitle { get; init; } = string.Empty;
    public string Domain { get; init; } = string.Empty;
    public string Url { get; init; } = string.Empty;
    public string UrlSource { get; init; } = "none";
    public bool AttemptedUiaRead { get; init; }
    public bool ActivatedWindow { get; init; }
    public bool IsSensitiveSite { get; init; }
    public int OpenBrowserWindows { get; init; }
    public string Summary { get; init; } = string.Empty;
    public string StatusMessage { get; init; } = string.Empty;
    public string CapturePreview { get; init; } = string.Empty;
    public BrowserCaptureReport? CaptureReport { get; init; }
    public IReadOnlyList<BrowserTabInfo> Tabs { get; init; } = [];
}
