namespace WinSpark.Domain.Models.Connectors;

/// <summary>Result of delivering a message to a WhatsApp group (Fetch-Webhook).</summary>
public sealed class WhatsAppGroupSendResult
{
    public bool Success { get; init; }
    public string FailureReason { get; init; } = string.Empty;
    public bool Verified { get; init; }
    public bool MessageAppeared { get; init; }
    public string Status { get; init; } = string.Empty;

    public static WhatsAppGroupSendResult Succeeded(string status, bool verified, bool appeared) =>
        new() { Success = true, Status = status, Verified = verified, MessageAppeared = appeared };

    public static WhatsAppGroupSendResult Failed(string reason) =>
        new() { Success = false, FailureReason = reason, Status = reason };
}

/// <summary>Result of OCR-binding a Fetch-Webhook group to a visible sidebar chat row.</summary>
public sealed class WhatsAppGroupBindingResolveResult
{
    public bool Success { get; init; }
    public string GroupName { get; init; } = string.Empty;
    public string MatchedChatName { get; init; } = string.Empty;
    public int ClickScreenX { get; init; }
    public int ClickScreenY { get; init; }
    public string Source { get; init; } = string.Empty;
    public string FailureReason { get; init; } = string.Empty;

    public static WhatsAppGroupBindingResolveResult Resolved(
        string groupName,
        string matchedChatName,
        int clickScreenX,
        int clickScreenY,
        string source) =>
        new()
        {
            Success = true,
            GroupName = groupName,
            MatchedChatName = matchedChatName,
            ClickScreenX = clickScreenX,
            ClickScreenY = clickScreenY,
            Source = source
        };

    public static WhatsAppGroupBindingResolveResult Failed(string groupName, string reason) =>
        new() { Success = false, GroupName = groupName, FailureReason = reason };
}

public sealed class FetchWebhookParseResult
{
    public bool HasMessage { get; init; }
    public string? MessageText { get; init; }
    public string? ExternalId { get; init; }
    public string ParseStrategy { get; init; } = string.Empty;
    public bool IsError { get; init; }
    public string? ErrorMessage { get; init; }

    public static FetchWebhookParseResult Blank(string strategy = "empty") =>
        new() { HasMessage = false, ParseStrategy = strategy };

    public static FetchWebhookParseResult WithMessage(string text, string strategy, string? externalId = null) =>
        new() { HasMessage = true, MessageText = text, ParseStrategy = strategy, ExternalId = externalId };

    public static FetchWebhookParseResult Error(string message) =>
        new() { IsError = true, ErrorMessage = message };
}

public static class FetchWebhookDefaults
{
    public const int MockPort = 5001;
    public const int MinPollIntervalSeconds = 3;
    public const int DefaultPollIntervalSeconds = 3;
    public const int MaxSendAttempts = 3;
    public const int RetryDelaySeconds = 30;

    public static string MockUrlForGroup(string groupName)
    {
        var slug = Uri.EscapeDataString(groupName.Trim());
        return $"http://localhost:{MockPort}/webhook/{slug}";
    }

    /// <summary>POST here to queue test messages (not the poll URL).</summary>
    public static string MockInjectUrlForGroup(string groupName)
    {
        var slug = Uri.EscapeDataString(groupName.Trim());
        return $"http://localhost:{MockPort}/api/inject/{slug}";
    }

    /// <summary>POST here to queue messages across all enabled bindings in add order (msg 1 → first group, msg 2 → second, …).</summary>
    public static string MockSharedInjectUrl => $"http://localhost:{MockPort}/api/inject";
}

public sealed class WhatsAppFetchApiResult
{
    public bool IsError { get; init; }
    public bool HasMessage { get; init; }
    public string? Message { get; init; }
    public string? ExternalId { get; init; }
    public string? ErrorMessage { get; init; }
    public string ParseStrategy { get; init; } = string.Empty;

    public static WhatsAppFetchApiResult Blank(string strategy = "empty") =>
        new() { HasMessage = false, ParseStrategy = strategy };

    public static WhatsAppFetchApiResult WithMessage(string message, string? externalId, string strategy = "plain-text") =>
        new() { HasMessage = true, Message = message, ExternalId = externalId, ParseStrategy = strategy };

    public static WhatsAppFetchApiResult Failed(string errorMessage) =>
        new() { IsError = true, ErrorMessage = errorMessage };
}
