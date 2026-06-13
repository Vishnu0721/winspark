namespace WinSpark.Domain.Entities;

public sealed class ApplicationStateEntity
{
    public long Id { get; init; }
    public string StateId { get; init; } = Guid.NewGuid().ToString("N");
    public string AppName { get; init; } = string.Empty;
    public string Platform { get; init; } = string.Empty;
    public int Version { get; init; } = 1;
    public string StateJson { get; init; } = "{}";
    public DateTime CapturedAtUtc { get; init; } = DateTime.UtcNow;
}
