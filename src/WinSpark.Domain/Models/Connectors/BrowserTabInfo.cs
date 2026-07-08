namespace WinSpark.Domain.Models.Connectors;

public sealed class BrowserTabInfo
{
    public string Title { get; init; } = string.Empty;
    public bool IsSelected { get; init; }
}
