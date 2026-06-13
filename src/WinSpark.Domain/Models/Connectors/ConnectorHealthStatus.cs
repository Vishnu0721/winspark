namespace WinSpark.Domain.Models.Connectors;

public sealed class ConnectorHealthStatus
{
    public string ConnectorId { get; init; } = string.Empty;
    public string DisplayName { get; init; } = string.Empty;
    public bool IsConnected { get; init; }
    public DateTime? LastScanUtc { get; init; }
    public bool CanRead { get; init; }
    public bool CanWrite { get; init; }
    public bool CanVerify { get; init; }
    public string? LastError { get; init; }
    public string Summary { get; init; } = string.Empty;
}
