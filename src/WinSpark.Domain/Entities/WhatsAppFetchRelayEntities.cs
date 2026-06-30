namespace WinSpark.Domain.Entities;

/// <summary>Fetch-Webhook message lifecycle (Read = Pending).</summary>
public enum WhatsAppFetchRelayMessageState
{
    Pending = 0, // Read
    Sending = 1,
    Sent = 2,
    Failed = 3,
    Retrying = 4
}

/// <summary>FetchWebhookBinding — one WhatsApp group bound to one GET API endpoint.</summary>
public sealed class WhatsAppFetchBindingEntity
{
    public string BindingId { get; init; } = Guid.NewGuid().ToString("N");
    public string GroupName { get; init; } = string.Empty;
    public string FetchUrl { get; init; } = string.Empty;
    public string ApiKey { get; init; } = string.Empty;
    public int PollIntervalSeconds { get; init; } = 60;
    public bool IsEnabled { get; init; } = true;
    public DateTime? LastFetchUtc { get; init; }
    public string LastFetchState { get; init; } = string.Empty;
    public DateTime? LastMessageReceivedUtc { get; init; }
    public DateTime? LastSendUtc { get; init; }
    public int TotalPolls { get; init; }
    public int TotalSent { get; init; }
    public string LastError { get; init; } = string.Empty;
    public DateTime CreatedAtUtc { get; init; } = DateTime.UtcNow;
    public DateTime UpdatedAtUtc { get; init; } = DateTime.UtcNow;
}

/// <summary>FetchWebhookMessage — persisted immediately after API read.</summary>
public sealed record WhatsAppFetchRelayMessageEntity
{
    public string MessageId { get; init; } = Guid.NewGuid().ToString("N");
    public string BindingId { get; init; } = string.Empty;
    public string? ExternalId { get; init; }
    public string MessageText { get; init; } = string.Empty;
    public string ContentHash { get; init; } = string.Empty;
    public WhatsAppFetchRelayMessageState State { get; init; } = WhatsAppFetchRelayMessageState.Pending;
    public DateTime FetchUtc { get; init; } = DateTime.UtcNow;
    public DateTime? SentUtc { get; init; }
    public DateTime? NextRetryUtc { get; init; }
    public string ParseStrategy { get; init; } = string.Empty;
    public string LastError { get; init; } = string.Empty;
    public int AttemptCount { get; init; }
}
