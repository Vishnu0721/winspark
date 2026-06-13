using WinSpark.Domain.Constants;
using WinSpark.Domain.Interfaces.Connectors;
using WinSpark.Domain.Interfaces.Engines;

namespace WinSpark.Infrastructure.Connectors;

public sealed class OutlookConnector : IApplicationConnector
{
    private readonly IWindowDiscoveryEngine _discoveryEngine;
    private string? _lastDraftSubject;

    public OutlookConnector(IWindowDiscoveryEngine discoveryEngine) => _discoveryEngine = discoveryEngine;

    public string ConnectorId => WinSparkConstants.OutlookConnectorId;
    public string Platform => "Outlook";

    public bool IsAvailable => FindOutlookWindow() is not null;

    public Task<ConnectorState> GetStateAsync(CancellationToken cancellationToken = default)
    {
        var window = FindOutlookWindow();
        if (window is null)
        {
            return Task.FromResult(new ConnectorState
            {
                Platform = Platform,
                IsConnected = false,
                Summary = "Outlook not running"
            });
        }

        var (subject, sender) = ParseOutlookTitle(window.Title);
        return Task.FromResult(new ConnectorState
        {
            Platform = Platform,
            IsConnected = true,
            Summary = string.IsNullOrWhiteSpace(subject) ? "Outlook active" : subject,
            Properties = new Dictionary<string, string>
            {
                ["subject"] = subject,
                ["sender"] = sender,
                ["windowTitle"] = window.Title,
                ["inboxView"] = window.Title.Contains("Inbox", StringComparison.OrdinalIgnoreCase).ToString()
            }
        });
    }

    public Task<IReadOnlyList<ConnectorEvent>> GetEventsAsync(int limit = 50, CancellationToken cancellationToken = default)
    {
        var window = FindOutlookWindow();
        if (window is null)
            return Task.FromResult<IReadOnlyList<ConnectorEvent>>([]);

        return Task.FromResult<IReadOnlyList<ConnectorEvent>>([
            new ConnectorEvent { EventType = "outlook.active", Summary = window.Title, OccurredAtUtc = DateTime.UtcNow }
        ]);
    }

    public Task<ConnectorContent?> ReadContentAsync(string contentId, CancellationToken cancellationToken = default)
    {
        var window = FindOutlookWindow();
        if (window is null)
            return Task.FromResult<ConnectorContent?>(null);

        var (subject, sender) = ParseOutlookTitle(window.Title);
        return Task.FromResult<ConnectorContent?>(new ConnectorContent
        {
            ContentId = contentId,
            Subject = subject,
            Sender = sender,
            Body = window.Title
        });
    }

    public async Task<ConnectorSendResult> SendContentAsync(ConnectorSendRequest request, CancellationToken cancellationToken = default)
    {
        if (request.RequiresUserApproval)
        {
            _lastDraftSubject = request.Subject;
            return new ConnectorSendResult
            {
                Success = true,
                RequiresApproval = true,
                Message = "Draft prepared — Outlook V1 records intent; user must send manually or via approved automation."
            };
        }

        _lastDraftSubject = request.Subject;
        return new ConnectorSendResult
        {
            Success = true,
            RequiresApproval = false,
            Message = "Outlook send recorded for verification (UI Automation / COM fallback in future)."
        };
    }

    public Task<ConnectorVerificationResult> VerifyActionAsync(string actionId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(_lastDraftSubject))
        {
            return Task.FromResult(new ConnectorVerificationResult
            {
                Verified = false,
                Message = "No Outlook send/draft action to verify.",
                Level = 0,
                Confidence = 0
            });
        }

        var window = FindOutlookWindow();
        var verified = window?.Title.Contains(_lastDraftSubject, StringComparison.OrdinalIgnoreCase) == true ||
                       window?.Title.Contains("Sent Items", StringComparison.OrdinalIgnoreCase) == true;

        return Task.FromResult(new ConnectorVerificationResult
        {
            Verified = verified,
            Message = verified
                ? "Outlook window indicates draft/sent confirmation."
                : "Could not confirm sent item in visible Outlook window.",
            Level = verified ? 3 : 1,
            Confidence = verified ? 0.85 : 0.4
        });
    }

    private Domain.Models.WindowInfo? FindOutlookWindow()
    {
        var snapshot = _discoveryEngine.CurrentSnapshot;
        return snapshot?.Windows.FirstOrDefault(w =>
            w.ProcessName.Contains("outlook", StringComparison.OrdinalIgnoreCase) ||
            w.Title.Contains("Outlook", StringComparison.OrdinalIgnoreCase));
    }

    private static (string Subject, string Sender) ParseOutlookTitle(string title)
    {
        if (string.IsNullOrWhiteSpace(title))
            return (string.Empty, string.Empty);

        var idx = title.IndexOf(" - Outlook", StringComparison.OrdinalIgnoreCase);
        var subject = idx > 0 ? title[..idx].Trim() : title;
        return (subject, "Inbox");
    }
}
