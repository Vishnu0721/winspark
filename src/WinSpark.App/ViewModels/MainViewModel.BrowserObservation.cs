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
    [ObservableProperty] private string _browserWindowTitle = "—";
    [ObservableProperty] private string _browserProcessInfo = "—";
    [ObservableProperty] private string _browserStateInfo = "—";
    [ObservableProperty] private string _browserCpuMemoryInfo = "—";
    [ObservableProperty] private string _browserCapturePreview = string.Empty;
    [ObservableProperty] private string _browserCaptureHeadline = string.Empty;

    public ObservableCollection<BrowserCaptureSectionViewModel> BrowserCaptureSections { get; } = [];

    public bool ShowBrowserSensitiveSiteWarning => SelectedAppIsBrowser && BrowserIsSensitiveSite;
    public bool HasBrowserCapturePreview => BrowserCaptureSections.Count > 0;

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

        SyncBrowserWindowMetadata();
        OnPropertyChanged(nameof(ObservationPanelSubtitle));
    }

    internal void ReconcileObservationTargetsAfterSnapshot()
    {
        if (SelectedWindow is null)
        {
            if (SelectedAppIsBrowser)
                SyncBrowserWindowMetadata();
            return;
        }

        UpdateWhatsAppSelectionState(SelectedWindow.ProcessName, SelectedWindow.Title);
        UpdateBrowserSelectionState(SelectedWindow.ProcessName, SelectedWindow.Title);

        if (SelectedAppIsBrowser)
        {
            SyncBrowserWindowMetadata();
            ApplyBrowserTitleFromSelection();
        }
    }

    private void SyncBrowserWindowMetadata()
    {
        var window = ResolveBrowserWindowForDisplay();
        if (window is null)
        {
            BrowserWindowTitle = "—";
            BrowserProcessInfo = "—";
            BrowserStateInfo = "—";
            BrowserCpuMemoryInfo = "—";
            return;
        }

        var live = _discoveryEngine.CurrentSnapshot?.Windows.FirstOrDefault(w => w.Handle == window.Handle);
        if (live is not null)
        {
            BrowserWindowTitle = string.IsNullOrWhiteSpace(live.Title) ? "—" : live.Title;
            var process = string.IsNullOrWhiteSpace(live.ProcessName) ? "N/A" : live.ProcessName;
            var pid = live.ProcessId > 0 ? live.ProcessId.ToString() : "N/A";
            BrowserProcessInfo = $"{process} / {pid}";
            BrowserStateInfo = $"{(live.IsActive ? "Active" : "Running")} ({live.WindowState})";
            BrowserCpuMemoryInfo = $"{live.CpuPercent:F1}% / {Domain.Models.WindowInfo.FormatBytes(live.MemoryBytes)}";
            return;
        }

        BrowserWindowTitle = string.IsNullOrWhiteSpace(window.Title) ? "—" : window.Title;
        BrowserProcessInfo = $"{window.ProcessDisplay} / {window.ProcessIdDisplay}";
        BrowserStateInfo = window.StateSummaryDisplay;
        BrowserCpuMemoryInfo = window.CpuMemorySummaryDisplay;
    }

    private WindowItemViewModel? ResolveBrowserWindowForDisplay()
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

    private void ResetBrowserObservationDisplay()
    {
        BrowserObservationStatus = "Select Chrome to view page context.";
        BrowserPageTitle = "—";
        BrowserDomain = "URL unavailable";
        BrowserUrl = "URL unavailable";
        BrowserUrlSource = "—";
        BrowserSummary = "—";
        BrowserIsSensitiveSite = false;
        BrowserCapturePreview = string.Empty;
        BrowserCaptureHeadline = string.Empty;
        BrowserCaptureSections.Clear();
        ClearBrowserAutomationTargets();
        BrowserWindowTitle = "—";
        BrowserProcessInfo = "—";
        BrowserStateInfo = "—";
        BrowserCpuMemoryInfo = "—";
        OnPropertyChanged(nameof(ShowBrowserSensitiveSiteWarning));
        OnPropertyChanged(nameof(HasBrowserCapturePreview));
    }

    [RelayCommand]
    private Task RefreshBrowserObservationAsync() =>
        RunBrowserObservationAsync(monitor: false, forceUia: true, userInitiated: true);

    [RelayCommand]
    private Task MonitorBrowserObservationAsync() =>
        RunBrowserObservationAsync(monitor: true, forceUia: true, userInitiated: true);

    internal void ApplyBrowserTitleFromSelection()
    {
        if (!SelectedAppIsBrowser)
            return;

        SyncBrowserWindowMetadata();

        var window = ResolveBrowserWindowForDisplay();
        if (window is null)
            return;

        var processName = BrowserObservationRules.ResolveProcessNameForObservation(
            window.ProcessName,
            window.Title);
        var (pageTitle, domain, _) = BrowserTitleRules.ParseTitle(window.Title, processName);
        var sensitive = BrowserTitleRules.IsSensitiveDomain(domain) ||
                        BrowserTitleRules.IsSensitiveDomain(pageTitle);

        BrowserPageTitle = string.IsNullOrWhiteSpace(pageTitle) ? "—" : pageTitle;
        BrowserDomain = string.IsNullOrWhiteSpace(domain) ? "URL unavailable" : domain;
        BrowserUrl = string.IsNullOrWhiteSpace(domain) ? "URL unavailable" : $"https://{domain}";
        BrowserUrlSource = "Window title";
        BrowserSummary = BrowserTitleRules.BuildSummary(
            BrowserProcessRules.ResolveBrowserDisplayName(processName),
            pageTitle,
            domain,
            "title");
        BrowserIsSensitiveSite = sensitive;
        BrowserObservationStatus = BuildBrowserSelectionStatus(window);
        OnPropertyChanged(nameof(ShowBrowserSensitiveSiteWarning));
    }

    private static string BuildBrowserSelectionStatus(WindowItemViewModel window)
    {
        if (window.WindowState == WindowStateKind.Minimized)
        {
            return "Chrome is minimized — title context only. Click Monitor to capture (briefly activates Chrome).";
        }

        if (!window.IsActive)
        {
            return "Title context ready. Focus Chrome and click Refresh, or use Monitor to activate and capture.";
        }

        return "Title context ready. Click Refresh for address bar URL, or Monitor for page snapshot.";
    }

    private async Task RunBrowserObservationAsync(bool monitor, bool forceUia, bool userInitiated = false)
    {
        if (!SelectedAppIsBrowser)
            return;

        SyncBrowserWindowMetadata();

        var window = ResolveBrowserWindowForDisplay();
        if (window is null)
        {
            await _dispatcher.InvokeAsync(() =>
                BrowserObservationStatus = "Select a browser window from the list.");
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
            _browserObservationCts?.Cancel();
            _browserObservationCts = new CancellationTokenSource();
            token = _browserObservationCts.Token;
        }

        try
        {
            await _browserObservationLock.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        var handle = window.Handle;
        var title = window.Title;
        var processName = BrowserObservationRules.ResolveProcessNameForObservation(
            window.ProcessName,
            title);

        try
        {
            await _dispatcher.InvokeAsync(() => BrowserObservationBusy = true);

            var result = monitor
                ? await _browserObservationService.MonitorWindowAsync(handle, title, processName, token)
                    .ConfigureAwait(false)
                : await _browserObservationService
                    .ObserveWindowAsync(handle, title, processName, forceUia || window.IsActive, token)
                    .ConfigureAwait(false);

            if (token.IsCancellationRequested)
                return;

            await ApplyBrowserObservationResultAsync(result, handle).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Superseded by a newer refresh/monitor request.
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "[Browser] Observation failed (monitor={Monitor})", monitor);
            await _dispatcher.InvokeAsync(() =>
                BrowserObservationStatus = monitor
                    ? "Monitor failed — try again with Chrome visible."
                    : "Refresh failed — title-only context may still apply.");
        }
        finally
        {
            _browserObservationLock.Release();
            await _dispatcher.InvokeAsync(() => BrowserObservationBusy = false);
        }
    }

    private async Task RefreshBrowserObservationCoreAsync(bool forceUia) =>
        await RunBrowserObservationAsync(monitor: false, forceUia: forceUia).ConfigureAwait(false);

    private async Task ApplyBrowserObservationResultAsync(
        Domain.Models.Connectors.BrowserObservationResult result,
        long handle)
    {
        await _dispatcher.InvokeAsync(() =>
        {
            if (!SelectedAppIsBrowser)
                return;

            var current = ResolveBrowserWindowForDisplay();
            if (current?.Handle != handle && SelectedWindow?.Handle != handle)
                return;

            SyncBrowserWindowMetadata();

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
            ApplyBrowserCaptureReport(result.CaptureReport);
            PopulateBrowserAutomationTargets(result.CaptureReport, result.Tabs);
            OnPropertyChanged(nameof(ShowBrowserSensitiveSiteWarning));
            OnPropertyChanged(nameof(HasBrowserCapturePreview));
        });
    }

    private void ApplyBrowserCaptureReport(Domain.Models.Connectors.BrowserCaptureReport? report)
    {
        BrowserCaptureSections.Clear();
        BrowserCaptureHeadline = string.Empty;
        BrowserCapturePreview = string.Empty;

        if (report is null)
        {
            OnPropertyChanged(nameof(HasBrowserCapturePreview));
            return;
        }

        BrowserCaptureHeadline = report.Headline;
        BrowserCapturePreview = report.FormattedSummary;
        foreach (var section in report.Sections)
        {
            if (section.Items.Count == 0)
                continue;

            BrowserCaptureSections.Add(new BrowserCaptureSectionViewModel(section.Title, section.Items));
        }

        OnPropertyChanged(nameof(HasBrowserCapturePreview));
    }

    partial void OnSelectedAppIsBrowserChanged(bool value)
    {
        OnPropertyChanged(nameof(ObservationPanelSubtitle));
        OnPropertyChanged(nameof(ShowGenericObservationPanel));
        OnPropertyChanged(nameof(ShowBrowserSensitiveSiteWarning));
    }
}
