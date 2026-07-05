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
    private static readonly TimeSpan UiaReadTimeout = TimeSpan.FromSeconds(2);

    private readonly IWindowDiscoveryEngine _discoveryEngine;
    private readonly IAutomationThreadManager _automationThreadManager;
    private readonly ILogger<BrowserObservationService> _logger;

    public BrowserObservationService(
        IWindowDiscoveryEngine discoveryEngine,
        IAutomationThreadManager automationThreadManager,
        ILogger<BrowserObservationService> logger)
    {
        _discoveryEngine = discoveryEngine;
        _automationThreadManager = automationThreadManager;
        _logger = logger;
    }

    public async Task<BrowserObservationResult> ObserveWindowAsync(
        long windowHandle,
        string windowTitle,
        string processName,
        bool attemptUiaRead,
        CancellationToken cancellationToken = default)
    {
        if (!BrowserProcessRules.IsSupportedBrowser(processName))
        {
            return new BrowserObservationResult
            {
                Success = false,
                StatusMessage = "Selected window is not a supported browser."
            };
        }

        var (pageTitle, domainFromTitle, browserName) = BrowserTitleRules.ParseTitle(windowTitle, processName);
        var openWindows = CountOpenBrowserWindows(processName);
        var url = string.Empty;
        var urlSource = "title";
        var attemptedUia = false;
        string? uiaUrl = null;

        if (attemptUiaRead &&
            windowHandle > 0 &&
            BrowserAddressBarReader.IsForegroundWindow(windowHandle))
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

        var status = attemptedUia
            ? string.IsNullOrWhiteSpace(uiaUrl)
                ? "Title context ready. Address bar not readable — keep Chrome focused and refresh."
                : "Address bar URL captured."
            : "Title context ready. Focus Chrome and refresh for address bar URL.";

        return new BrowserObservationResult
        {
            Success = true,
            BrowserName = browserName,
            PageTitle = pageTitle,
            Domain = domain,
            Url = url,
            UrlSource = urlSource,
            AttemptedUiaRead = attemptedUia,
            IsSensitiveSite = sensitive,
            OpenBrowserWindows = openWindows,
            Summary = BrowserTitleRules.BuildSummary(browserName, pageTitle, domain, urlSource),
            StatusMessage = status
        };
    }

    private int CountOpenBrowserWindows(string processName)
    {
        var snapshot = _discoveryEngine.CurrentSnapshot;
        if (snapshot is null)
            return 0;

        return snapshot.Windows.Count(w =>
            w.ProcessName.Equals(processName, StringComparison.OrdinalIgnoreCase));
    }
}
