namespace WinSpark.Domain.Models.Connectors;

public sealed class ObservationActionResult
{
    public bool Success { get; init; }
    public string Message { get; init; } = string.Empty;
}
