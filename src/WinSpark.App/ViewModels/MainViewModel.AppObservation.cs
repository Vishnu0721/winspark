using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using WinSpark.Domain.Enums;
using WinSpark.Domain.Interfaces.Connectors;
using WinSpark.Domain.Utilities;

namespace WinSpark.App.ViewModels;

public partial class MainViewModel
{
    private IAppWindowObservationService _appWindowObservationService = null!;
    private readonly SemaphoreSlim _appObservationLock = new(1, 1);
    private CancellationTokenSource? _appObservationCts;

    [ObservableProperty] private bool _selectedAppIsObserved;
    [ObservableProperty] private AppObservationKind _selectedAppObservationKind = AppObservationKind.None;
    [ObservableProperty] private string _appObservationStatus = "Select a supported application to view context.";
    [ObservableProperty] private string _appObservationHeadline = "—";
    [ObservableProperty] private string _appPrimaryValue = "—";
    [ObservableProperty] private string _appSecondaryValue = "—";
    [ObservableProperty] private string _appSummary = "—";
    [ObservableProperty] private bool _appObservationBusy;
    [ObservableProperty] private string _appWindowTitle = "—";
    [ObservableProperty] private string _appProcessInfo = "—";
    [ObservableProperty] private string _appStateInfo = "—";
    [ObservableProperty] private string _appCpuMemoryInfo = "—";
    [ObservableProperty] private string _appCaptureHeadline = string.Empty;

    public ObservableCollection<BrowserCaptureSectionViewModel> AppCaptureSections { get; } = [];

    public string AppObservationPanelTitle =>
        SelectedAppObservationKind == AppObservationKind.None
            ? "Application context"
            : $"{AppObservationRules.ResolveDisplayName(SelectedAppObservationKind)} context";

    public string AppPrimaryLabel => SelectedAppObservationKind switch
    {
        AppObservationKind.Outlook => "View:",
        AppObservationKind.Explorer => "Folder:",
        AppObservationKind.Wps => "Document:",
        AppObservationKind.Cursor or AppObservationKind.VsCode => "File:",
        AppObservationKind.Notepad => "Document:",
        _ => "Context:"
    };

    public string AppSecondaryLabel => SelectedAppObservationKind switch
    {
        AppObservationKind.Outlook => "Mailbox:",
        AppObservationKind.Explorer => "Window:",
        AppObservationKind.Wps => "Type:",
        AppObservationKind.Cursor or AppObservationKind.VsCode => "Workspace:",
        AppObservationKind.Notepad => "Type:",
        _ => "Details:"
    };

    public string AppSnapshotTitle => SelectedAppObservationKind switch
    {
        AppObservationKind.Explorer => "Folder snapshot",
        AppObservationKind.Outlook => "Mailbox snapshot",
        AppObservationKind.Wps => "Document snapshot",
        AppObservationKind.Cursor or AppObservationKind.VsCode => "Editor snapshot",
        _ => "Window snapshot"
    };

    public bool HasAppCapturePreview => AppCaptureSections.Count > 0;

    private void InitializeAppObservation(IAppWindowObservationService appWindowObservationService)
    {
        _appWindowObservationService = appWindowObservationService;
    }

    internal static bool IsAppObservationTarget(string? processName, string? windowTitle) =>
        AppObservationRules.IsObservationTarget(processName, windowTitle);

    internal bool IsObservedApplicationGroup(ApplicationGroupViewModel? app = null)
    {
        app ??= SelectedApplication;
        if (app is null)
            return SelectedAppIsObserved;

        if (IsWhatsAppApplicationGroup(app) || IsBrowserApplicationGroup(app))
            return false;

        return app.Windows.Any(w => IsAppObservationTarget(w.ProcessName, w.Title));
    }

    private void UpdateAppObservationSelectionState(string? processName, string? windowTitle)
    {
        var kind = AppObservationRules.ResolveKind(processName, windowTitle);
        var isObserved = kind != AppObservationKind.None;

        if (SelectedAppIsObserved != isObserved || SelectedAppObservationKind != kind)
        {
            SelectedAppIsObserved = isObserved;
            SelectedAppObservationKind = kind;
            OnPropertyChanged(nameof(ShowGenericObservationPanel));
            OnPropertyChanged(nameof(AppObservationPanelTitle));
            OnPropertyChanged(nameof(AppPrimaryLabel));
            OnPropertyChanged(nameof(AppSecondaryLabel));
            OnPropertyChanged(nameof(AppSnapshotTitle));
            OnPropertyChanged(nameof(ObservationPanelSubtitle));

            if (!isObserved)
            {
                ResetAppObservationDisplay();
                return;
            }
        }
        else if (!isObserved)
        {
            return;
        }

        SyncAppWindowMetadata();
        OnPropertyChanged(nameof(ObservationPanelSubtitle));
    }

    internal void ReconcileAppObservationAfterSnapshot()
    {
        if (SelectedWindow is null)
        {
            if (SelectedAppIsObserved)
                SyncAppWindowMetadata();
            return;
        }

        UpdateAppObservationSelectionState(SelectedWindow.ProcessName, SelectedWindow.Title);
        if (SelectedAppIsObserved)
        {
            SyncAppWindowMetadata();
            ApplyAppTitleFromSelection();
        }
    }

    internal void ApplyAppTitleFromSelection()
    {
        if (!SelectedAppIsObserved)
            return;

        SyncAppWindowMetadata();

        var window = ResolveAppWindowForDisplay();
        if (window is null)
            return;

        var (headline, primary, secondary, summary) =
            AppTitleRules.Parse(SelectedAppObservationKind, window.Title);

        AppObservationHeadline = headline;
        AppPrimaryValue = primary;
        AppSecondaryValue = secondary;
        AppSummary = summary;
        AppObservationStatus = BuildAppSelectionStatus(window);
    }

    private static string BuildAppSelectionStatus(WindowItemViewModel window)
    {
        if (window.WindowState == WindowStateKind.Minimized)
        {
            return "Window is minimized — title context only. Click Monitor to capture (briefly activates the app).";
        }

        if (!window.IsActive)
        {
            return "Title context ready. Focus the window and click Refresh, or use Monitor to activate and capture.";
        }

        return "Title context ready. Click Refresh to update, or Monitor for a structured snapshot.";
    }

    private void SyncAppWindowMetadata()
    {
        var window = ResolveAppWindowForDisplay();
        if (window is null)
        {
            AppWindowTitle = "—";
            AppProcessInfo = "—";
            AppStateInfo = "—";
            AppCpuMemoryInfo = "—";
            return;
        }

        var live = _discoveryEngine.CurrentSnapshot?.Windows.FirstOrDefault(w => w.Handle == window.Handle);
        if (live is not null)
        {
            AppWindowTitle = string.IsNullOrWhiteSpace(live.Title) ? "—" : live.Title;
            var process = string.IsNullOrWhiteSpace(live.ProcessName) ? "N/A" : live.ProcessName;
            var pid = live.ProcessId > 0 ? live.ProcessId.ToString() : "N/A";
            AppProcessInfo = $"{process} / {pid}";
            AppStateInfo = $"{(live.IsActive ? "Active" : "Running")} ({live.WindowState})";
            AppCpuMemoryInfo = $"{live.CpuPercent:F1}% / {Domain.Models.WindowInfo.FormatBytes(live.MemoryBytes)}";
            return;
        }

        AppWindowTitle = string.IsNullOrWhiteSpace(window.Title) ? "—" : window.Title;
        AppProcessInfo = $"{window.ProcessDisplay} / {window.ProcessIdDisplay}";
        AppStateInfo = window.StateSummaryDisplay;
        AppCpuMemoryInfo = window.CpuMemorySummaryDisplay;
    }

    private WindowItemViewModel? ResolveAppWindowForDisplay()
    {
        if (SelectedWindow is not null)
            return SelectedWindow;

        if (_pinnedWindowHandle is long handle)
        {
            return ActiveWindows.FirstOrDefault(w => w.Handle == handle)
                   ?? Applications.SelectMany(a => a.Windows).FirstOrDefault(w => w.Handle == handle);
        }

        return null;
    }

    private void ResetAppObservationDisplay()
    {
        AppObservationStatus = "Select a supported application to view context.";
        AppObservationHeadline = "—";
        AppPrimaryValue = "—";
        AppSecondaryValue = "—";
        AppSummary = "—";
        AppCaptureHeadline = string.Empty;
        AppCaptureSections.Clear();
        ClearAppAutomationTargets();
        AppWindowTitle = "—";
        AppProcessInfo = "—";
        AppStateInfo = "—";
        AppCpuMemoryInfo = "—";
        OnPropertyChanged(nameof(HasAppCapturePreview));
    }

    [RelayCommand]
    private Task RefreshAppObservationAsync() =>
        RunAppObservationAsync(monitor: false, userInitiated: true);

    [RelayCommand]
    private Task MonitorAppObservationAsync() =>
        RunAppObservationAsync(monitor: true, userInitiated: true);

    private async Task RunAppObservationAsync(bool monitor, bool userInitiated = false)
    {
        if (!SelectedAppIsObserved)
            return;

        SyncAppWindowMetadata();

        var window = ResolveAppWindowForDisplay();
        if (window is null)
        {
            await _dispatcher.InvokeAsync(() =>
                AppObservationStatus = "Select an application window from the list.");
            return;
        }

        CancellationToken token;
        if (userInitiated)
        {
            PinObservationToUserSelection();
            token = CancellationToken.None;
        }
        else
        {
            _appObservationCts?.Cancel();
            _appObservationCts = new CancellationTokenSource();
            token = _appObservationCts.Token;
        }

        try
        {
            await _appObservationLock.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        var handle = window.Handle;
        var title = window.Title;
        var processName = window.ProcessName;

        try
        {
            await _dispatcher.InvokeAsync(() => AppObservationBusy = true);

            var result = monitor
                ? await _appWindowObservationService.MonitorWindowAsync(handle, title, processName, token)
                    .ConfigureAwait(false)
                : await _appWindowObservationService.ObserveWindowAsync(handle, title, processName, token)
                    .ConfigureAwait(false);

            if (token.IsCancellationRequested)
                return;

            await ApplyAppObservationResultAsync(result, handle).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Superseded by a newer refresh/monitor request.
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "[AppObservation] Observation failed (monitor={Monitor})", monitor);
            await _dispatcher.InvokeAsync(() =>
                AppObservationStatus = monitor
                    ? "Monitor failed — try again with the window visible."
                    : "Refresh failed — title-only context may still apply.");
        }
        finally
        {
            _appObservationLock.Release();
            await _dispatcher.InvokeAsync(() => AppObservationBusy = false);
        }
    }

    private async Task RefreshAppObservationCoreAsync() =>
        await RunAppObservationAsync(monitor: false).ConfigureAwait(false);

    private async Task ApplyAppObservationResultAsync(
        Domain.Models.Connectors.AppWindowObservationResult result,
        long handle)
    {
        await _dispatcher.InvokeAsync(() =>
        {
            if (!SelectedAppIsObserved)
                return;

            var current = ResolveAppWindowForDisplay();
            if (current?.Handle != handle && SelectedWindow?.Handle != handle)
                return;

            SyncAppWindowMetadata();

            AppObservationHeadline = string.IsNullOrWhiteSpace(result.Headline) ? "—" : result.Headline;
            AppPrimaryValue = string.IsNullOrWhiteSpace(result.PrimaryValue) ? "—" : result.PrimaryValue;
            AppSecondaryValue = string.IsNullOrWhiteSpace(result.SecondaryValue) ? "—" : result.SecondaryValue;
            AppSummary = result.Summary;
            AppObservationStatus = result.StatusMessage;
            ApplyAppCaptureReport(result.CaptureReport);
            PopulateAppAutomationTargets(result.CaptureReport);
            OnPropertyChanged(nameof(HasAppCapturePreview));
        });
    }

    private void ApplyAppCaptureReport(Domain.Models.Connectors.BrowserCaptureReport? report)
    {
        AppCaptureSections.Clear();
        AppCaptureHeadline = string.Empty;

        if (report is null)
        {
            OnPropertyChanged(nameof(HasAppCapturePreview));
            return;
        }

        AppCaptureHeadline = report.Headline;
        foreach (var section in report.Sections)
        {
            if (section.Items.Count == 0)
                continue;

            AppCaptureSections.Add(new BrowserCaptureSectionViewModel(section.Title, section.Items));
        }

        OnPropertyChanged(nameof(HasAppCapturePreview));
    }

    partial void OnSelectedAppIsObservedChanged(bool value)
    {
        OnPropertyChanged(nameof(ObservationPanelSubtitle));
        OnPropertyChanged(nameof(ShowGenericObservationPanel));
    }

    partial void OnSelectedAppObservationKindChanged(AppObservationKind value)
    {
        OnPropertyChanged(nameof(AppObservationPanelTitle));
        OnPropertyChanged(nameof(AppPrimaryLabel));
        OnPropertyChanged(nameof(AppSecondaryLabel));
        OnPropertyChanged(nameof(AppSnapshotTitle));
        OnPropertyChanged(nameof(ObservationPanelSubtitle));
        OnPropertyChanged(nameof(IsOutlookAutomationAvailable));
    }
}
