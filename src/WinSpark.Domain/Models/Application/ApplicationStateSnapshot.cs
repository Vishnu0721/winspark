namespace WinSpark.Domain.Models.Application;

public sealed class ApplicationStateSnapshot
{
    public string AppName { get; init; } = string.Empty;
    public string Platform { get; init; } = string.Empty;
    public string State { get; init; } = string.Empty;
    public int Version { get; init; } = 1;
    public IReadOnlyDictionary<string, object> Properties { get; init; } = new Dictionary<string, object>();
    public DateTime CapturedAtUtc { get; init; } = DateTime.UtcNow;
}
