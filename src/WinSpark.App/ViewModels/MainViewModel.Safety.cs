using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinSpark.App.Services;
using WinSpark.Domain.Constants;
using WinSpark.Domain.Interfaces.Automation;
using WinSpark.Domain.Interfaces.Services;

namespace WinSpark.App.ViewModels;

public partial class MainViewModel
{
    private IAutomationSafetyPolicy _safetyPolicy = null!;
    private IRetentionService _retentionService = null!;
    private AutomationComponentCatalog _componentCatalog = null!;

    [ObservableProperty] private bool _requireDangerousConfirmation = true;
    [ObservableProperty] private int _retentionDays = WinSparkConstants.DefaultRetentionDays;
    [ObservableProperty] private string _safetyStatus = string.Empty;
    [ObservableProperty] private string _allowlistSearch = string.Empty;

    public ObservableCollection<AllowlistItemViewModel> SafetyAllowlistItems { get; } = [];

    private void InitializeSafety(
        IAutomationSafetyPolicy safetyPolicy,
        IRetentionService retentionService,
        AutomationComponentCatalog componentCatalog)
    {
        _safetyPolicy = safetyPolicy;
        _retentionService = retentionService;
        _componentCatalog = componentCatalog;
    }

    private async Task InitializeSafetyAsync()
    {
        RequireDangerousConfirmation = await _safetyPolicy.GetRequireDangerousConfirmationAsync().ConfigureAwait(false);
        RetentionDays = _retentionService.RetentionDays;

        var allowlisted = await _safetyPolicy.GetAllowlistedActionsAsync().ConfigureAwait(false);
        var actions = _componentCatalog.GetActions();

        await _dispatcher.InvokeAsync(() =>
        {
            SafetyAllowlistItems.Clear();
            foreach (var action in actions)
            {
                var item = new AllowlistItemViewModel
                {
                    TypeId = action.TypeId,
                    DisplayName = action.Label,
                    Level = _safetyPolicy.GetActionLevel(action.TypeId).ToString()
                };
                item.IsAllowlisted = allowlisted.Contains(action.TypeId, StringComparer.OrdinalIgnoreCase);
                SafetyAllowlistItems.Add(item);
            }
            SafetyStatus = "Safety settings loaded.";
        });
    }

    [RelayCommand]
    private async Task SaveSafetySettingsAsync()
    {
        await _safetyPolicy.SetRequireDangerousConfirmationAsync(RequireDangerousConfirmation).ConfigureAwait(false);
        await _retentionService.SetRetentionDaysAsync(RetentionDays).ConfigureAwait(false);

        var allowlisted = SafetyAllowlistItems.Where(i => i.IsAllowlisted).Select(i => i.TypeId).ToList();
        await _safetyPolicy.SetAllowlistedActionsAsync(allowlisted).ConfigureAwait(false);

        var savedAllowlist = await _safetyPolicy.GetAllowlistedActionsAsync().ConfigureAwait(false);
        await _dispatcher.InvokeAsync(() =>
        {
            foreach (var item in SafetyAllowlistItems)
                item.IsAllowlisted = savedAllowlist.Contains(item.TypeId, StringComparer.OrdinalIgnoreCase);
            SafetyStatus = $"Safety settings saved at {DateTime.Now:HH:mm:ss} ({savedAllowlist.Count} allowlisted actions).";
        });
    }

    [RelayCommand]
    private async Task SetRetentionDaysAsync(string? daysText)
    {
        if (int.TryParse(daysText, out var days))
            RetentionDays = days;
        await _retentionService.SetRetentionDaysAsync(RetentionDays).ConfigureAwait(false);
        await _dispatcher.InvokeAsync(() => SafetyStatus = $"Retention set to {RetentionDays} days.");
    }

    [RelayCommand]
    private async Task ApplyRetentionNowAsync()
    {
        await _retentionService.ApplyRetentionAsync().ConfigureAwait(false);
        await _dispatcher.InvokeAsync(() => SafetyStatus = $"Retention applied ({RetentionDays} days).");
    }

    partial void OnAllowlistSearchChanged(string value)
    {
        _ = RefreshAllowlistFilterAsync(value);
    }

    private async Task RefreshAllowlistFilterAsync(string search)
    {
        var allowlisted = await _safetyPolicy.GetAllowlistedActionsAsync().ConfigureAwait(false);
        var actions = _componentCatalog.GetActions(search);

        await _dispatcher.InvokeAsync(() =>
        {
            SafetyAllowlistItems.Clear();
            foreach (var action in actions)
            {
                var item = new AllowlistItemViewModel
                {
                    TypeId = action.TypeId,
                    DisplayName = action.Label,
                    Level = _safetyPolicy.GetActionLevel(action.TypeId).ToString()
                };
                item.IsAllowlisted = allowlisted.Contains(action.TypeId, StringComparer.OrdinalIgnoreCase);
                SafetyAllowlistItems.Add(item);
            }
        });
    }
}

public partial class AllowlistItemViewModel : ObservableObject
{
    public string TypeId { get; init; } = string.Empty;
    public string DisplayName { get; init; } = string.Empty;
    public string Level { get; init; } = string.Empty;

    [ObservableProperty] private bool _isAllowlisted;
}
