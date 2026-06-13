namespace WinSpark.Domain.Interfaces.Connectors;

/// <summary>
/// Deep-integration contract for messaging and productivity applications.
/// </summary>
public interface IApplicationConnector
{
    string ConnectorId { get; }
    string Platform { get; }
    bool IsAvailable { get; }

    Task<ConnectorState> GetStateAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<ConnectorEvent>> GetEventsAsync(int limit = 50, CancellationToken cancellationToken = default);
    Task<ConnectorContent?> ReadContentAsync(string contentId, CancellationToken cancellationToken = default);
    Task<ConnectorSendResult> SendContentAsync(ConnectorSendRequest request, CancellationToken cancellationToken = default);
    Task<ConnectorVerificationResult> VerifyActionAsync(string actionId, CancellationToken cancellationToken = default);
}

public sealed class ConnectorState
{
    public string Platform { get; init; } = string.Empty;
    public bool IsConnected { get; init; }
    public string Summary { get; init; } = string.Empty;
    public IReadOnlyDictionary<string, string> Properties { get; init; } = new Dictionary<string, string>();
}

public sealed class ConnectorEvent
{
    public string EventId { get; init; } = Guid.NewGuid().ToString("N");
    public string EventType { get; init; } = string.Empty;
    public string Summary { get; init; } = string.Empty;
    public DateTime OccurredAtUtc { get; init; } = DateTime.UtcNow;
}

public sealed class ConnectorContent
{
    public string ContentId { get; init; } = string.Empty;
    public string Subject { get; init; } = string.Empty;
    public string Body { get; init; } = string.Empty;
    public string Sender { get; init; } = string.Empty;
}

public sealed class ConnectorSendRequest
{
    public string Destination { get; init; } = string.Empty;
    public string Subject { get; init; } = string.Empty;
    public string Body { get; init; } = string.Empty;
    public bool RequiresUserApproval { get; init; } = true;
}

public sealed class ConnectorSendResult
{
    public bool Success { get; init; }
    public bool RequiresApproval { get; init; } = true;
    public string Message { get; init; } = string.Empty;
}

public sealed class ConnectorVerificationResult
{
    public bool Verified { get; init; }
    public string Message { get; init; } = string.Empty;
    public int Level { get; init; }
    public double Confidence { get; init; }
}
