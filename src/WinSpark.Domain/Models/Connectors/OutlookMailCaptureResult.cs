namespace WinSpark.Domain.Models.Connectors;

public sealed class OutlookMailCaptureResult
{
    public bool Success { get; init; }
    public string Message { get; init; } = string.Empty;
    public OutlookMailContext? Mail { get; init; }
}
