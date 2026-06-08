namespace WinSpark.Domain.Entities;

public sealed class IntentHistoryEntity
{
    public long Id { get; set; }
    public string OriginalInput { get; set; } = string.Empty;
    public string InterpretedIntent { get; set; } = string.Empty;
    public string? DraftRuleJson { get; set; }
    public bool WasApproved { get; set; }
    public bool WasRejected { get; set; }
    public DateTime ProcessedAtUtc { get; set; }
}
