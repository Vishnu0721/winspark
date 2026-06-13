using System.Text.Json;
using WinSpark.Domain.Entities;
using WinSpark.Domain.Models.Automation;

namespace WinSpark.Infrastructure.Automation;

internal static class AutomationRuleMapper
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false
    };

    public static AutomationRuleDefinition ToDefinition(AutomationRuleEntity entity) => new()
    {
        Id = entity.Id,
        Name = entity.Name,
        Description = entity.Description,
        IsEnabled = entity.IsEnabled,
        Trigger = new AutomationTriggerDefinition
        {
            TypeId = entity.TriggerTypeId,
            Parameters = Deserialize<Dictionary<string, string>>(entity.TriggerConfigJson)
        },
        Conditions = DeserializeList<AutomationConditionDefinition>(entity.ConditionsJson),
        Actions = DeserializeList<AutomationActionDefinition>(entity.ActionsJson)
    };

    public static AutomationRuleEntity ToEntity(AutomationRuleDefinition definition)
    {
        var now = DateTime.UtcNow;
        return new AutomationRuleEntity
        {
            Id = definition.Id,
            Name = definition.Name,
            Description = definition.Description,
            IsEnabled = definition.IsEnabled,
            TriggerTypeId = definition.Trigger.TypeId,
            TriggerConfigJson = Serialize(definition.Trigger.Parameters ?? new Dictionary<string, string>()),
            ConditionsJson = Serialize(definition.Conditions),
            ActionsJson = Serialize(definition.Actions),
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };
    }

    public static string Serialize<T>(T value) => JsonSerializer.Serialize(value, JsonOptions);

    public static T Deserialize<T>(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return Activator.CreateInstance<T>()!;

        try
        {
            return JsonSerializer.Deserialize<T>(json, JsonOptions) ?? Activator.CreateInstance<T>()!;
        }
        catch
        {
            return Activator.CreateInstance<T>()!;
        }
    }

    private static IReadOnlyList<T> DeserializeList<T>(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return [];

        try
        {
            return JsonSerializer.Deserialize<List<T>>(json, JsonOptions) ?? [];
        }
        catch
        {
            return [];
        }
    }
}
