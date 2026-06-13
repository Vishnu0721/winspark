using System.Text.RegularExpressions;
using WinSpark.Domain.Constants;
using WinSpark.Domain.Interfaces.Connectors;
using WinSpark.Domain.Interfaces.Engines;

namespace WinSpark.Infrastructure.Connectors;

public sealed class BrowserConnector : IApplicationConnector
{
    private readonly IWindowDiscoveryEngine _discoveryEngine;

    public BrowserConnector(IWindowDiscoveryEngine discoveryEngine) => _discoveryEngine = discoveryEngine;

    public string ConnectorId => WinSparkConstants.BrowserConnectorId;
    public string Platform => "Browser";

    public bool IsAvailable
    {
        get
        {
            var window = FindBrowserWindow();
            return window is not null;
        }
    }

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

        var (domain, page) = ParseBrowserTitle(window.Title, window.ProcessName);
        return Task.FromResult(new ConnectorState
        {
            Platform = Platform,
            IsConnected = true,
            Summary = $"{domain} — {page}",
            Properties = new Dictionary<string, string>
            {
                ["domain"] = domain,
                ["page"] = page,
                ["url"] = domain,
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

        var (domain, page) = ParseBrowserTitle(window.Title, window.ProcessName);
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
                   w.ProcessName.Contains("chrome", StringComparison.OrdinalIgnoreCase) ||
                   w.ProcessName.Contains("msedge", StringComparison.OrdinalIgnoreCase))
               ?? snapshot.Windows.FirstOrDefault(w =>
                   w.Title.Contains("http", StringComparison.OrdinalIgnoreCase));
    }

    private static (string Domain, string Page) ParseBrowserTitle(string title, string processName)
    {
        var browser = processName.Contains("edge", StringComparison.OrdinalIgnoreCase) ? "Edge" : "Chrome";
        if (string.IsNullOrWhiteSpace(title))
            return (browser, "Unknown page");

        var cleaned = title;
        foreach (var suffix in new[] { " - Google Chrome", " - Microsoft​ Edge", " - Microsoft Edge", " - Profile" })
        {
            var idx = cleaned.LastIndexOf(suffix, StringComparison.OrdinalIgnoreCase);
            if (idx > 0)
                cleaned = cleaned[..idx].Trim();
        }

        var urlMatch = Regex.Match(cleaned, @"(https?://[^\s]+)", RegexOptions.IgnoreCase);
        if (urlMatch.Success)
        {
            var url = urlMatch.Value;
            try
            {
                var uri = new Uri(url);
                return (uri.Host, cleaned);
            }
            catch
            {
                return (url, cleaned);
            }
        }

        return (browser, cleaned);
    }
}
