using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinSpark.Domain.Enums;
using WinSpark.Domain.Models;
using WinSpark.Domain.Utilities;

namespace WinSpark.App.ViewModels;

public partial class MainViewModel
{
    private DateTime _userSelectionLockedUntilUtc = DateTime.MinValue;
    private static readonly TimeSpan UserSelectionLockDuration = TimeSpan.FromSeconds(12);

    public ObservableCollection<WindowItemViewModel> ActiveWindows { get; } = [];

    [ObservableProperty] private bool _followActiveWindow = true;

    public string SelectedWindowDisplayTitle =>
        SelectedWindow?.DisplayTitle
        ?? ResolveBrowserWindowForDisplay()?.DisplayTitle
        ?? ResolveAppWindowForDisplay()?.DisplayTitle
        ?? (SelectedAppIsBrowser ? BrowserPageTitle : null)
        ?? (SelectedAppIsObserved ? AppObservationHeadline : null)
        ?? "Select an active window";

    public string ObservationPanelSubtitle =>
        SelectedAppIsWhatsApp
            ? (IsWhatsAppWebhookAutomationSelected
                ? "Configure webhook polling and automatic message sending."
                : "Draft an AI reply from the open chat — you approve before anything is sent.")
            : SelectedAppIsBrowser
                ? "Monitor to capture tabs and actions, then run them from winSpark."
                : SelectedAppIsObserved
                    ? $"Monitor {AppObservationRules.ResolveDisplayName(SelectedAppObservationKind)} to capture actions, then run them from winSpark."
                    : SelectedWindow is null
                        ? "Select a window on the left — choose WhatsApp to set up automation."
                        : $"{SelectedWindow.FriendlyName} — webhook automation is available for WhatsApp.";

    public bool ShowGenericObservationPanel =>
        !SelectedAppIsWhatsApp && !SelectedAppIsBrowser && !SelectedAppIsObserved;

    public bool ShowSelectedWindowActiveIndicator => SelectedWindow?.IsActive == true;

    public bool ShowObservationPanel => !ShowAdvancedPlatformTabs;

    public bool HasSelectedWindow => SelectedWindow is not null;

    partial void OnFollowActiveWindowChanged(bool value)
    {
        if (value)
            _userSelectionLockedUntilUtc = DateTime.MinValue;
    }

    private void PinObservationToUserSelection()
    {
        _userSelectionLockedUntilUtc = DateTime.UtcNow.Add(UserSelectionLockDuration);
        if (FollowActiveWindow)
            FollowActiveWindow = false;
    }

    internal static bool IsWhatsAppObservationTarget(string? processName, string? windowTitle) =>
        WhatsAppWindowTitles.IsObservationTarget(processName, windowTitle);

    private static bool IsWinSparkOwnWindow(WindowItemViewModel window) =>
        window.ProcessName.Contains("winSpark", StringComparison.OrdinalIgnoreCase) ||
        (window.FriendlyName.Contains("winSpark", StringComparison.OrdinalIgnoreCase) &&
         window.Title.Contains("Automation", StringComparison.OrdinalIgnoreCase));

    internal bool IsWhatsAppApplicationGroup(ApplicationGroupViewModel? app = null)
    {
        app ??= SelectedApplication;
        if (app is null)
            return SelectedAppIsWhatsApp;

        return SelectedAppIsWhatsApp ||
               app.Windows.Any(w => IsWhatsAppObservationTarget(w.ProcessName, w.Title));
    }

    internal static string ResolveApplicationGroupKey(WindowInfo window) =>
        WhatsAppWindowTitles.IsObservationTarget(window.ProcessName, window.Title)
            ? "WhatsApp"
            : window.ProcessName;

    [RelayCommand]
    private void SelectActiveWindow(WindowItemViewModel? window)
    {
        if (window is null)
            return;

        ApplyWindowSelection(window, userInitiated: true);
    }

    private void SyncActiveWindowsList()
    {
        var incoming = Applications
            .SelectMany(a => a.Windows)
            .Where(w => !IsWinSparkOwnWindow(w))
            .OrderByDescending(w => w.IsActive)
            .ThenBy(w => w.DisplayLabel, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var selectedHandle = SelectedWindow?.Handle;

        ActiveWindows.Clear();
        foreach (var window in incoming)
            ActiveWindows.Add(window);

        if (selectedHandle is long handle)
        {
            var canonical = ActiveWindows.FirstOrDefault(w => w.Handle == handle);
            if (canonical is not null && !ReferenceEquals(SelectedWindow, canonical))
            {
                _suppressSelectionSideEffects = true;
                try
                {
                    SelectedWindow = canonical;
                }
                finally
                {
                    _suppressSelectionSideEffects = false;
                }
            }
        }
    }

    private void FollowForegroundIfAllowed(Domain.Models.WindowDiscoverySnapshot snapshot)
    {
        if (!FollowActiveWindow || DateTime.UtcNow < _userSelectionLockedUntilUtc)
            return;

        var active = snapshot.ActiveWindow ?? snapshot.Windows.FirstOrDefault(w => w.IsActive);
        if (active is null)
            return;

        if (IsWhatsAppObservationTarget(active.ProcessName, active.Title) && !SelectedAppIsWhatsApp)
            return;

        var window = ActiveWindows.FirstOrDefault(w => w.Handle == active.Handle);
        if (window is null)
            return;

        if (ReferenceEquals(SelectedWindow, window))
            return;

        ApplyWindowSelection(window, userInitiated: false);
    }

    private void ApplyWindowSelection(WindowItemViewModel window, bool userInitiated)
    {
        if (userInitiated)
            PinObservationToUserSelection();

        _suppressSelectionSideEffects = true;
        try
        {
            if (!ReferenceEquals(SelectedWindow, window))
                SelectedWindow = window;

            var app = Applications.FirstOrDefault(a =>
                string.Equals(a.ProcessName, window.ProcessName, StringComparison.OrdinalIgnoreCase));
            if (app is not null && !ReferenceEquals(SelectedApplication, app))
                SelectedApplication = app;
        }
        finally
        {
            _suppressSelectionSideEffects = false;
        }

        RunSelectionSideEffects();
    }

    internal void RunSelectionSideEffects()
    {
        if (SelectedWindow is null)
            return;

        UpdateWhatsAppSelectionState(SelectedWindow.ProcessName, SelectedWindow.Title);
        UpdateBrowserSelectionState(SelectedWindow.ProcessName, SelectedWindow.Title);
        UpdateAppObservationSelectionState(SelectedWindow.ProcessName, SelectedWindow.Title);

        if (SelectedAppIsWhatsApp)
        {
            _ = BootstrapWhatsAppCommandPanelAsync();
            return;
        }

        if (SelectedAppIsBrowser)
        {
            ApplyBrowserTitleFromSelection();
            return;
        }

        if (SelectedAppIsObserved)
        {
            ApplyAppTitleFromSelection();
            return;
        }
    }

    private void OnWindowActivatedEvent(Domain.Entities.EventEntity evt)
    {
        if (!FollowActiveWindow || DateTime.UtcNow < _userSelectionLockedUntilUtc)
            return;

        if (evt.EventType != EventTypeKind.WindowActivated)
            return;

        var window = ActiveWindows.FirstOrDefault(w => w.Handle == evt.WindowHandle);
        if (window is null)
            return;

        if (IsWhatsAppObservationTarget(window.ProcessName, window.Title) && !SelectedAppIsWhatsApp)
            return;

        _dispatcher.InvokeAsync(() => ApplyWindowSelection(window, userInitiated: false));
    }
}
