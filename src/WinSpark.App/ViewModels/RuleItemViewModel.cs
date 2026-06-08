using CommunityToolkit.Mvvm.ComponentModel;
using WinSpark.Domain.Models.Automation;

namespace WinSpark.App.ViewModels;

public partial class RuleItemViewModel : ObservableObject
{
    public long Id { get; private set; }

    [ObservableProperty]
    private string _name = string.Empty;

    [ObservableProperty]
    private string _description = string.Empty;

    [ObservableProperty]
    private bool _isEnabled;

    [ObservableProperty]
    private string _triggerDisplay = string.Empty;

    [ObservableProperty]
    private string _conditionsDisplay = string.Empty;

    [ObservableProperty]
    private string _actionsDisplay = string.Empty;

    public AutomationRuleDefinition Definition { get; private set; } = new();

    public string StatusDisplay => IsEnabled ? "Enabled" : "Disabled";

    public void UpdateFrom(AutomationRuleDefinition definition, IReadOnlyDictionary<string, string> triggerNames, IReadOnlyDictionary<string, string> conditionNames, IReadOnlyDictionary<string, string> actionNames)
    {
        Definition = definition;
        Id = definition.Id;
        Name = definition.Name;
        Description = definition.Description;
        IsEnabled = definition.IsEnabled;
        TriggerDisplay = triggerNames.TryGetValue(definition.Trigger.TypeId, out var t) ? t : definition.Trigger.TypeId;
        ConditionsDisplay = definition.Conditions.Count == 0
            ? "Always"
            : string.Join(" AND ", definition.Conditions.Select(c => conditionNames.TryGetValue(c.TypeId, out var n) ? n : c.TypeId));
        ActionsDisplay = string.Join(" → ", definition.Actions.Select(a => actionNames.TryGetValue(a.TypeId, out var n) ? n : a.TypeId));
        OnPropertyChanged(nameof(StatusDisplay));
    }
}
