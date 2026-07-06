namespace WinSpark.Domain.Models.Connectors;

public sealed class BrowserCaptureReport
{
    public string Headline { get; init; } = string.Empty;
    public IReadOnlyList<BrowserCaptureSection> Sections { get; init; } = [];
    public string FormattedSummary { get; init; } = string.Empty;
}

public sealed class BrowserCaptureSection
{
    public string Title { get; init; } = string.Empty;
    public IReadOnlyList<string> Items { get; init; } = [];
}
