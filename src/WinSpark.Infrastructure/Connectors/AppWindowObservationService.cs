using Microsoft.Extensions.Logging;
using WinSpark.Domain.Enums;
using WinSpark.Domain.Interfaces.Automation;
using WinSpark.Domain.Interfaces.Connectors;
using WinSpark.Domain.Interfaces.Engines;
using WinSpark.Domain.Models.Connectors;
using WinSpark.Domain.Utilities;
using WinSpark.Infrastructure.Connectors.App;

namespace WinSpark.Infrastructure.Connectors;

public sealed class AppWindowObservationService : IAppWindowObservationService
{
    private static readonly TimeSpan UiaReadTimeout = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan MonitorTimeout = TimeSpan.FromSeconds(8);

    private readonly IWindowDiscoveryEngine _discoveryEngine;
    private readonly IWindowActionService _windowActions;
    private readonly IAutomationThreadManager _automationThreadManager;
    private readonly ILogger<AppWindowObservationService> _logger;

    public AppWindowObservationService(
        IWindowDiscoveryEngine discoveryEngine,
        IWindowActionService windowActions,
        IAutomationThreadManager automationThreadManager,
        ILogger<AppWindowObservationService> logger)
    {
        _discoveryEngine = discoveryEngine;
        _windowActions = windowActions;
        _automationThreadManager = automationThreadManager;
        _logger = logger;
    }

    public Task<AppWindowObservationResult> ObserveWindowAsync(
        long windowHandle,
        string windowTitle,
        string processName,
        CancellationToken cancellationToken = default) =>
        ObserveCoreAsync(
            windowHandle,
            windowTitle,
            processName,
            captureContent: false,
            activateFirst: false,
            cancellationToken);

    public async Task<AppWindowObservationResult> MonitorWindowAsync(
        long windowHandle,
        string windowTitle,
        string processName,
        CancellationToken cancellationToken = default)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(MonitorTimeout);

        var previousForeground = AppWindowForegroundHelper.CaptureForegroundHandle();
        var winSparkHandle = AppWindowForegroundHelper.CaptureWinSparkHandle(_discoveryEngine);
        var activated = await AppWindowForegroundHelper
            .ActivateWindowAsync(_windowActions, windowHandle, timeoutCts.Token)
            .ConfigureAwait(false);

        try
        {
            return await ObserveCoreAsync(
                windowHandle,
                windowTitle,
                processName,
                captureContent: true,
                activateFirst: activated,
                cancellationToken: timeoutCts.Token);
        }
        finally
        {
            await AppWindowForegroundHelper
                .TryRestoreForegroundAsync(_windowActions, winSparkHandle, previousForeground, CancellationToken.None)
                .ConfigureAwait(false);
        }
    }

    private async Task<AppWindowObservationResult> ObserveCoreAsync(
        long windowHandle,
        string windowTitle,
        string processName,
        bool captureContent,
        bool activateFirst,
        CancellationToken cancellationToken)
    {
        var kind = AppObservationRules.ResolveKind(processName, windowTitle);
        if (kind == AppObservationKind.None)
        {
            return new AppWindowObservationResult
            {
                Success = false,
                StatusMessage = "Selected window is not a supported application."
            };
        }

        var appName = AppObservationRules.ResolveDisplayName(kind);
        var (headline, primary, secondary, summary) = AppTitleRules.Parse(kind, windowTitle);
        BrowserCaptureReport? captureReport = null;

        var canCapture = captureContent &&
                         windowHandle > 0 &&
                         (activateFirst || AppWindowForegroundHelper.IsForegroundWindow(windowHandle));

        if (canCapture)
        {
            try
            {
                using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeoutCts.CancelAfter(UiaReadTimeout);
                captureReport = await _automationThreadManager
                    .InvokeAsync(
                        () => AppWindowContentReader.TryReadCaptureReport(
                            windowHandle,
                            kind,
                            headline,
                            secondary),
                        timeoutCts.Token)
                    .ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "App content preview read failed for handle {Handle}", windowHandle);
            }
        }

        return new AppWindowObservationResult
        {
            Success = true,
            AppKind = kind,
            AppName = appName,
            Headline = headline,
            PrimaryValue = primary,
            SecondaryValue = secondary,
            Summary = summary,
            ActivatedWindow = activateFirst,
            StatusMessage = BuildStatusMessage(activateFirst, captureReport),
            CaptureReport = captureReport
        };
    }

    private static string BuildStatusMessage(bool activatedWindow, BrowserCaptureReport? captureReport)
    {
        var hasSections = captureReport?.Sections.Count > 0;

        if (activatedWindow && hasSections)
            return "Application activated — snapshot captured. Use Actions below. Focus returned to winSpark.";

        if (activatedWindow)
            return "Application activated — title context updated. Focus returned to winSpark.";

        return "Title context ready. Focus the window and refresh, or use Monitor to activate and capture.";
    }
}
