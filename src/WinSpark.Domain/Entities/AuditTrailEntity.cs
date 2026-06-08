using WinSpark.Domain.Enums;

namespace WinSpark.Domain.Entities;

public sealed class AuditTrailEntity
{
    public long Id { get; set; }
    public long? RuleId { get; set; }
    public string RuleName { get; set; } = string.Empty;
    public string TriggeredBy { get; set; } = string.Empty;
    public string ActionName { get; set; } = string.Empty;
    public long TargetWindowHandle { get; set; }
    public string TargetProcessName { get; set; } = string.Empty;
    public string TargetWindowTitle { get; set; } = string.Empty;
    public DateTime ExecutedAtUtc { get; set; }
    public AuditResultKind Result { get; set; }
    public bool Success { get; set; }
    public string Details { get; set; } = string.Empty;
    public string? ErrorMessage { get; set; }
}
