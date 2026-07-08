namespace WinSpark.Domain.Models.Connectors;

public sealed class OutlookMailContext
{
    public string Subject { get; init; } = string.Empty;
    public string Sender { get; init; } = string.Empty;
    public string SenderEmail { get; init; } = string.Empty;
    public string Received { get; init; } = string.Empty;
    public string Preview { get; init; } = string.Empty;
    public string BodySnippet { get; init; } = string.Empty;
}
