namespace WinSpark.Domain.Entities;

public sealed class AIMemoryEntity
{
    public long Id { get; set; }
    public string MemoryKind { get; set; } = string.Empty;
    public string Key { get; set; } = string.Empty;
    public string ContentJson { get; set; } = "{}";
    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
}
