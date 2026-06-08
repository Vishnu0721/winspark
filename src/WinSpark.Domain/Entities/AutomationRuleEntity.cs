namespace WinSpark.Domain.Entities;

public sealed class AutomationRuleEntity
{
    public long Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public bool IsEnabled { get; set; } = true;
    public string TriggerTypeId { get; set; } = string.Empty;
    public string TriggerConfigJson { get; set; } = "{}";
    public string ConditionsJson { get; set; } = "[]";
    public string ActionsJson { get; set; } = "[]";
    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
}
