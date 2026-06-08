using CommunityToolkit.Mvvm.ComponentModel;
using WinSpark.Domain.Enums;
using WinSpark.Domain.Models;

namespace WinSpark.App.ViewModels;

public partial class UiControlNodeViewModel : ObservableObject
{
    public string Name { get; }
    public string AutomationId { get; }
    public string ClassName { get; }
    public ControlTypeKind ControlType { get; }
    public string? Value { get; }
    public string? HelpText { get; }
    public bool IsEnabled { get; }
    public bool IsOffscreen { get; }
    public IReadOnlyList<UiControlNodeViewModel> Children { get; }

    public string DisplayName => string.IsNullOrWhiteSpace(Name) ? $"({ControlType})" : Name;
    public string TypeDisplay => ControlType.ToString();
    public int ChildCount => Children.Count;

    public UiControlNodeViewModel(UiControlInfo control)
    {
        Name = control.Name;
        AutomationId = control.AutomationId;
        ClassName = control.ClassName;
        ControlType = control.ControlType;
        Value = control.Value;
        HelpText = control.HelpText;
        IsEnabled = control.IsEnabled;
        IsOffscreen = control.IsOffscreen;
        Children = control.Children.Select(c => new UiControlNodeViewModel(c)).ToList();
    }
}
