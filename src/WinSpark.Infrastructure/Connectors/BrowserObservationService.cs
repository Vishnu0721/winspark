using Microsoft.Extensions.Logging;
using WinSpark.Domain.Interfaces.Automation;
using WinSpark.Domain.Interfaces.Connectors;
using WinSpark.Domain.Interfaces.Engines;
using WinSpark.Domain.Models.Connectors;
using WinSpark.Domain.Utilities;
using WinSpark.Infrastructure.Connectors.Browser;

namespace WinSpark.Infrastructure.Connectors;

public sealed class BrowserObservationService : IBrowserObservationService
{
    private static readonly TimeSpan UiaReadTimeout = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan MonitorTimeout = TimeSpan.FromSeconds(8);

    private readonly IWindowDiscoveryEngine _discoveryEngine;
    private readonly IWindowActionService _windowActions;
    private readonly IAutomationThreadManager _automationThreadManager;
    private readonly ILogger<BrowserObservationService> _logger;

    public BrowserObservationService(
        IWindowDiscoveryEngine discoveryEngine,
        IWindowActionService windowActions,
        IAutomationThreadManager automationThreadManager,
        ILogger<BrowserObservationService> logger)
    {
        _discoveryEngine = discoveryEngine;
        _windowActions = windowActions;
        _automationThreadManager = automationThreadManager;
        _logger = logger;
    }

    public Task<BrowserObservationResult> ObserveWindowAsync(
        long windowHandle,
        string windowTitle,
        string processName,
        bool attemptUiaRead,
        CancellationToken cancellationToken = default) =>
        ObserveCoreAsync(
            windowHandle,
            windowTitle,
            processName,
            attemptUiaRead,
            captureContent: false,
            activateFirst: false,
            cancellationToken);

    public async Task<BrowserObservationResult> MonitorWindowAsync(
        long windowHandle,
        string windowTitle,
        string processName,
        CancellationToken cancellationToken = default)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(MonitorTimeout);

        var previousForeground = BrowserForegroundHelper.CaptureForegroundHandle();
        var winSparkHandle = BrowserForegroundHelper.CaptureWinSparkHandle(_discoveryEngine);
        var activated = await BrowserForegroundHelper
            .ActivateBrowserAsync(_windowActions, windowHandle, timeoutCts.Token)
            .ConfigureAwait(false);

        try
        {
            return await ObserveCoreAsync(
                windowHandle,
                windowTitle,
                processName,
                attemptUiaRead: true,
                captureContent: true,
                activateFirst: activated,
                cancellationToken: timeoutCts.Token);
        }
        finally
        {
            await BrowserForegroundHelper
                .TryRestoreForegroundAsync(_windowActions, winSparkHandle, previousForeground, CancellationToken.None)
                .ConfigureAwait(false);
        }
    }

    private async Task<BrowserObservationResult> ObserveCoreAsync(
        long windowHandle,
        string windowTitle,
        string processName,
        bool attemptUiaRead,
        bool captureContent,
        bool activateFirst,
        CancellationToken cancellationToken)
    {
        var effectiveProcess = BrowserObservationRules.ResolveProcessNameForObservation(processName, windowTitle);
        if (!BrowserProcessRules.IsSupportedBrowser(effectiveProcess) &&
            !BrowserTitleRules.LooksLikeBrowserWindowTitle(windowTitle))
        {
            return new BrowserObservationResult
            {
                Success = false,
                StatusMessage = "Selected window is not a supported browser."
            };
        }

        var (pageTitle, domainFromTitle, browserName) = BrowserTitleRules.ParseTitle(windowTitle, effectiveProcess);
        var openWindows = CountOpenBrowserWindows(effectiveProcess);
        var url = string.Empty;
        var urlSource = "title";
        var attemptedUia = false;
        string? uiaUrl = null;
        BrowserCaptureReport? captureReport = null;
        IReadOnlyList<BrowserTabInfo> tabs = [];

        var canAttemptUia = attemptUiaRead &&
                            windowHandle > 0 &&
                            (activateFirst || BrowserAddressBarReader.IsForegroundWindow(windowHandle));

        if (canAttemptUia)
        {
            attemptedUia = true;
            try
            {
                using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeoutCts.CancelAfter(UiaReadTimeout);
                uiaUrl = await _automationThreadManager
                    .InvokeAsync(() => BrowserAddressBarReader.TryRead(windowHandle), timeoutCts.Token)
                    .ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                _logger.LogDebug("Browser address bar UIA read timed out for handle {Handle}", windowHandle);
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Browser address bar UIA read failed for handle {Handle}", windowHandle);
            }
        }

        if (captureContent && windowHandle > 0 &&
            (activateFirst || BrowserAddressBarReader.IsForegroundWindow(windowHandle)))
        {
            try
            {
                using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeoutCts.CancelAfter(UiaReadTimeout);
                captureReport = await _automationThreadManager
                    .InvokeAsync(
                        () => BrowserContentReader.TryReadCaptureReport(windowHandle, pageTitle, domainFromTitle),
                        timeoutCts.Token)
                    .ConfigureAwait(false);

                tabs = await _automationThreadManager
                    .InvokeAsync(() => BrowserTabReader.TryReadTabs(windowHandle), timeoutCts.Token)
                    .ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Browser content preview read failed for handle {Handle}", windowHandle);
            }
        }

        var domain = domainFromTitle;
        if (!string.IsNullOrWhiteSpace(uiaUrl))
        {
            url = uiaUrl;
            urlSource = "uia";
            domain = BrowserTitleRules.ExtractHost(uiaUrl) ?? domainFromTitle;
        }
        else if (!string.IsNullOrWhiteSpace(domainFromTitle))
        {
            url = domainFromTitle.Contains('.') ? "https://" + domainFromTitle : string.Empty;
        }

        var sensitive = BrowserTitleRules.IsSensitiveDomain(domain) ||
                        BrowserTitleRules.IsSensitiveDomain(url) ||
                        BrowserTitleRules.IsSensitiveDomain(pageTitle);

        var status = BuildStatusMessage(attemptedUia, uiaUrl, activateFirst, captureReport, tabs, attemptUiaRead);

        return new BrowserObservationResult
        {
            Success = true,
            BrowserName = browserName,
            PageTitle = pageTitle,
            Domain = domain,
            Url = url,
            UrlSource = urlSource,
            AttemptedUiaRead = attemptedUia,
            ActivatedWindow = activateFirst,
            IsSensitiveSite = sensitive,
            OpenBrowserWindows = openWindows,
            Summary = BrowserTitleRules.BuildSummary(browserName, pageTitle, domain, urlSource),
            StatusMessage = status,
            CaptureReport = captureReport,
            CapturePreview = captureReport?.FormattedSummary ?? string.Empty,
            Tabs = tabs
        };
    }

    private static string BuildStatusMessage(
        bool attemptedUia,
        string? uiaUrl,
        bool activatedWindow,
        BrowserCaptureReport? captureReport,
        IReadOnlyList<BrowserTabInfo> tabs,
        bool userRequestedUia)
    {
        var hasSections = captureReport?.Sections.Count > 0;
        var hasTabs = tabs.Count > 0;

        if (activatedWindow && (hasSections || hasTabs))
        {
            return hasTabs
                ? $"Browser activated — snapshot captured ({tabs.Count} tab(s) detected). Use Actions below. Focus returned to winSpark."
                : "Browser activated — snapshot captured. Focus returned to winSpark.";
        }

        if (activatedWindow)
            return "Browser activated — title/URL updated. Focus returned to winSpark.";

        if (attemptedUia && !string.IsNullOrWhiteSpace(uiaUrl))
            return "Address bar URL captured.";

        if (attemptedUia)
            return "Title context ready. Address bar not readable — use Monitor or keep Chrome focused and refresh.";

        if (userRequestedUia)
            return "Title context ready. Focus Chrome and refresh, or use Monitor to activate and capture.";

        return "Title context ready.";
    }

    private int CountOpenBrowserWindows(string processName)
    {
        var snapshot = _discoveryEngine.CurrentSnapshot;
        if (snapshot is null)
            return 0;

        var normalized = BrowserProcessRules.NormalizeProcessName(processName);
        return snapshot.Windows.Count(w =>
            string.Equals(
                BrowserProcessRules.NormalizeProcessName(w.ProcessName),
                normalized,
                StringComparison.OrdinalIgnoreCase));
    }
}
