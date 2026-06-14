using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinSpark.App.Services;
using WinSpark.Domain.Constants;
using WinSpark.Domain.Interfaces.Repositories;

namespace WinSpark.App.ViewModels;

public partial class MainViewModel
{
    private ISettingsRepository _appearanceSettings = null!;

    public IReadOnlyList<string> AvailableUiThemes { get; } = ["Light"];

    [ObservableProperty] private string _selectedUiTheme = "Light";
    [ObservableProperty] private bool _showTechnicalProcessDetails;
    [ObservableProperty] private string _appearanceStatus = string.Empty;

    public bool ShowTechnicalProcessDetailsInUi =>
        ShowTechnicalProcessDetails || ShowAdvancedPlatformTabs;

    partial void OnShowTechnicalProcessDetailsChanged(bool value) =>
        OnPropertyChanged(nameof(ShowTechnicalProcessDetailsInUi));

    partial void OnSelectedUiThemeChanged(string value) =>
        AppThemeManager.Apply(AppThemeManager.ToThemeId(value));

    private void InitializeAppearance(ISettingsRepository settingsRepository) =>
        _appearanceSettings = settingsRepository;

    private async Task InitializeAppearanceAsync()
    {
        var theme = await _appearanceSettings.GetValueAsync(WinSparkConstants.SettingsUiTheme).ConfigureAwait(false);
        SelectedUiTheme = AppThemeManager.ToDisplayName(theme);
        AppThemeManager.Apply(AppThemeManager.ToThemeId(SelectedUiTheme));

        var debug = await _appearanceSettings.GetValueAsync(WinSparkConstants.SettingsShowTechnicalProcessDetails)
            .ConfigureAwait(false);
        ShowTechnicalProcessDetails = string.Equals(debug, "true", StringComparison.OrdinalIgnoreCase);
    }

    [RelayCommand]
    private async Task SaveAppearanceSettingsAsync()
    {
        await _appearanceSettings
            .SetValueAsync(WinSparkConstants.SettingsUiTheme, AppThemeManager.ToThemeId(SelectedUiTheme))
            .ConfigureAwait(false);
        await _appearanceSettings
            .SetValueAsync(
                WinSparkConstants.SettingsShowTechnicalProcessDetails,
                ShowTechnicalProcessDetails ? "true" : "false")
            .ConfigureAwait(false);

        AppThemeManager.Apply(AppThemeManager.ToThemeId(SelectedUiTheme));
        AppearanceStatus = $"Appearance saved at {DateTime.Now:HH:mm:ss}.";
    }
}
