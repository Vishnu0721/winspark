using WinSpark.Domain.Constants;
using WinSpark.Domain.Interfaces.Connectors;
using WinSpark.Domain.Interfaces.Engines;
using WinSpark.Domain.Utilities;

namespace WinSpark.Infrastructure.Connectors;

public sealed class BrowserConnector : IApplicationConnector
{
    private readonly IWindowDiscoveryEngine _discoveryEngine;

    public BrowserConnector(IWindowDiscoveryEngine discoveryEngine) => _discoveryEngine = discoveryEngine;

    public string ConnectorId => WinSparkConstants.BrowserConnectorId;
    public string Platform => "Browser";

    public bool IsAvailable => FindBrowserWindow() is not null;

    public Task<ConnectorState> GetStateAsync(CancellationToken cancellationToken = default)
    {
        var window = FindBrowserWindow();
        if (window is null)
        {
            return Task.FromResult(new ConnectorState
            {
                Platform = Platform,
                IsConnected = false,
                Summary = "No supported browser window found"
            });
        }

        var (page, domain, browserName) = BrowserTitleRules.ParseTitle(window.Title, window.ProcessName);
        return Task.FromResult(new ConnectorState
        {
            Platform = Platform,
            IsConnected = true,
            Summary = $"{browserName}: {page} — {(string.IsNullOrEmpty(domain) ? "URL unavailable" : domain)}",
            Properties = new Dictionary<string, string>
            {
                ["domain"] = string.IsNullOrEmpty(domain) ? "URL unavailable" : domain,
                ["page"] = page,
                ["url"] = string.IsNullOrEmpty(domain) ? "URL unavailable" : domain,
                ["title"] = window.Title,
                ["process"] = window.ProcessName
            }
        });
    }

    public Task<IReadOnlyList<ConnectorEvent>> GetEventsAsync(int limit = 50, CancellationToken cancellationToken = default)
    {
        var window = FindBrowserWindow();
        if (window is null)
            return Task.FromResult<IReadOnlyList<ConnectorEvent>>([]);

        return Task.FromResult<IReadOnlyList<ConnectorEvent>>([
            new ConnectorEvent
            {
                EventType = "browser.active",
                Summary = window.Title,
                OccurredAtUtc = DateTime.UtcNow
            }
        ]);
    }

    public Task<ConnectorContent?> ReadContentAsync(string contentId, CancellationToken cancellationToken = default)
    {
        var window = FindBrowserWindow();
        if (window is null)
            return Task.FromResult<ConnectorContent?>(null);

        var (page, domain, _) = BrowserTitleRules.ParseTitle(window.Title, window.ProcessName);
        return Task.FromResult<ConnectorContent?>(new ConnectorContent
        {
            ContentId = contentId,
            Subject = page,
            Body = window.Title,
            Sender = domain
        });
    }

    public Task<ConnectorSendResult> SendContentAsync(ConnectorSendRequest request, CancellationToken cancellationToken = default) =>
        Task.FromResult(new ConnectorSendResult
        {
            Success = false,
            Message = "Browser connector is read-only in V1."
        });

    public Task<ConnectorVerificationResult> VerifyActionAsync(string actionId, CancellationToken cancellationToken = default) =>
        Task.FromResult(new ConnectorVerificationResult
        {
            Verified = IsAvailable,
            Message = IsAvailable ? "Browser window is active." : "Browser not available.",
            Level = IsAvailable ? 1 : 0,
            Confidence = IsAvailable ? 0.7 : 0
        });

    private Domain.Models.WindowInfo? FindBrowserWindow()
    {
        var snapshot = _discoveryEngine.CurrentSnapshot;
        if (snapshot is null)
            return null;

        return snapshot.Windows.FirstOrDefault(w =>
                   BrowserProcessRules.IsSupportedBrowser(w.ProcessName))
               ?? snapshot.Windows.FirstOrDefault(w =>
                   w.Title.Contains("http", StringComparison.OrdinalIgnoreCase));
    }
}
