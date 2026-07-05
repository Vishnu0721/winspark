using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using WinSpark.Domain.Interfaces.Connectors;
using WinSpark.Domain.Utilities;

namespace WinSpark.App.ViewModels;

public partial class MainViewModel
{
    private IBrowserObservationService _browserObservationService = null!;
    private readonly SemaphoreSlim _browserObservationLock = new(1, 1);
    private CancellationTokenSource? _browserObservationCts;

    [ObservableProperty] private bool _selectedAppIsBrowser;
    [ObservableProperty] private string _browserObservationStatus = "Select Chrome to view page context.";
    [ObservableProperty] private string _browserPageTitle = "—";
    [ObservableProperty] private string _browserDomain = "URL unavailable";
    [ObservableProperty] private string _browserUrl = "URL unavailable";
    [ObservableProperty] private string _browserUrlSource = "—";
    [ObservableProperty] private string _browserSummary = "—";
    [ObservableProperty] private bool _browserIsSensitiveSite;
    [ObservableProperty] private bool _browserObservationBusy;

    public bool ShowBrowserSensitiveSiteWarning => SelectedAppIsBrowser && BrowserIsSensitiveSite;

    private void InitializeBrowserObservation(IBrowserObservationService browserObservationService)
    {
        _browserObservationService = browserObservationService;
    }

    internal static bool IsBrowserObservationTarget(string? processName, string? windowTitle) =>
        BrowserObservationRules.IsObservationTarget(processName, windowTitle);

    internal bool IsBrowserApplicationGroup(ApplicationGroupViewModel? app = null)
    {
        app ??= SelectedApplication;
        if (app is null)
            return SelectedAppIsBrowser;

        if (IsWhatsAppApplicationGroup(app))
            return false;

        return app.Windows.Any(w => IsBrowserObservationTarget(w.ProcessName, w.Title));
    }

    private void UpdateBrowserSelectionState(string? processName, string? windowTitle)
    {
        var isBrowser = IsBrowserObservationTarget(processName, windowTitle);
        if (SelectedAppIsBrowser != isBrowser)
        {
            SelectedAppIsBrowser = isBrowser;
            OnPropertyChanged(nameof(ShowGenericObservationPanel));
            OnPropertyChanged(nameof(ShowBrowserSensitiveSiteWarning));
            OnPropertyChanged(nameof(ObservationPanelSubtitle));

            if (!isBrowser)
            {
                ResetBrowserObservationDisplay();
                return;
            }
        }
        else if (!isBrowser)
        {
            return;
        }

        OnPropertyChanged(nameof(ObservationPanelSubtitle));
    }

    internal void ReconcileObservationTargetsAfterSnapshot()
    {
        if (SelectedWindow is null)
            return;

        UpdateWhatsAppSelectionState(SelectedWindow.ProcessName, SelectedWindow.Title);
        UpdateBrowserSelectionState(SelectedWindow.ProcessName, SelectedWindow.Title);
    }

    private void ResetBrowserObservationDisplay()
    {
        BrowserObservationStatus = "Select Chrome to view page context.";
        BrowserPageTitle = "—";
        BrowserDomain = "URL unavailable";
        BrowserUrl = "URL unavailable";
        BrowserUrlSource = "—";
        BrowserSummary = "—";
        BrowserIsSensitiveSite = false;
        OnPropertyChanged(nameof(ShowBrowserSensitiveSiteWarning));
    }

    [RelayCommand]
    private Task RefreshBrowserObservationAsync() => RefreshBrowserObservationCoreAsync(forceUia: true);

    private async Task RefreshBrowserObservationCoreAsync(bool forceUia)
    {
        if (!SelectedAppIsBrowser || SelectedWindow is null)
            return;

        if (!await _browserObservationLock.WaitAsync(0).ConfigureAwait(false))
            return;

        _browserObservationCts?.Cancel();
        _browserObservationCts = new CancellationTokenSource();
        var token = _browserObservationCts.Token;
        var handle = SelectedWindow.Handle;
        var title = SelectedWindow.Title;
        var processName = BrowserObservationRules.ResolveProcessNameForObservation(
            SelectedWindow.ProcessName,
            title);
        var attemptUia = forceUia || SelectedWindow.IsActive;

        try
        {
            await _dispatcher.InvokeAsync(() => BrowserObservationBusy = true);

            var result = await _browserObservationService
                .ObserveWindowAsync(handle, title, processName, attemptUia, token)
                .ConfigureAwait(false);

            if (token.IsCancellationRequested)
                return;

            await _dispatcher.InvokeAsync(() =>
            {
                if (SelectedWindow?.Handle != handle)
                    return;

                BrowserPageTitle = string.IsNullOrWhiteSpace(result.PageTitle) ? "—" : result.PageTitle;
                BrowserDomain = string.IsNullOrWhiteSpace(result.Domain) ? "URL unavailable" : result.Domain;
                BrowserUrl = string.IsNullOrWhiteSpace(result.Url) ? BrowserDomain : result.Url;
                BrowserUrlSource = result.UrlSource switch
                {
                    "uia" => "Address bar (UIA)",
                    "title" => "Window title",
                    _ => "Unavailable"
                };
                BrowserSummary = result.Summary;
                BrowserIsSensitiveSite = result.IsSensitiveSite;
                BrowserObservationStatus = result.StatusMessage;
                OnPropertyChanged(nameof(ShowBrowserSensitiveSiteWarning));
            });
        }
        catch (OperationCanceledException)
        {
            // Selection changed mid-refresh.
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "[Browser] Observation refresh failed");
            await _dispatcher.InvokeAsync(() =>
                BrowserObservationStatus = "Browser context refresh failed — title-only context may still apply.");
        }
        finally
        {
            _browserObservationLock.Release();
            await _dispatcher.InvokeAsync(() => BrowserObservationBusy = false);
        }
    }

    partial void OnSelectedAppIsBrowserChanged(bool value)
    {
        OnPropertyChanged(nameof(ObservationPanelSubtitle));
        OnPropertyChanged(nameof(ShowGenericObservationPanel));
        OnPropertyChanged(nameof(ShowBrowserSensitiveSiteWarning));
    }
}
