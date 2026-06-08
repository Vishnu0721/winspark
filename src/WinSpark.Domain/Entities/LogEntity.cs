namespace WinSpark.Domain.Entities;

public sealed class LogEntity
{
    public long Id { get; set; }
    public string Level { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
    public string Source { get; set; } = string.Empty;
    public string? Exception { get; set; }
    public DateTime TimestampUtc { get; set; }
}
