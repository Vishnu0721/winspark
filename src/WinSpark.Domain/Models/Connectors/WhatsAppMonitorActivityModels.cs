namespace WinSpark.Domain.Models.Connectors;

public sealed class WhatsAppMonitorActivityEntry
{
    public DateTime TimestampUtc { get; init; } = DateTime.UtcNow;
    public string ChatName { get; init; } = string.Empty;
    public string Category { get; init; } = string.Empty;
    public string Message { get; init; } = string.Empty;
}

public enum WhatsAppActivityLogViewMode
{
    AllChats,
    SelectedChatOnly,
    VerifyAndSendOnly
}

public sealed class WebhookProbeResult
{
    public bool Success { get; init; }
    public int StatusCode { get; init; }
    public string Detail { get; init; } = string.Empty;

    public static WebhookProbeResult Ok(int statusCode, string detail = "HTTP 200 OK") =>
        new() { Success = true, StatusCode = statusCode, Detail = detail };

    public static WebhookProbeResult Failed(int statusCode, string detail) =>
        new() { Success = false, StatusCode = statusCode, Detail = detail };
}
