namespace WinSpark.Domain.Models.Connectors;

public enum HarnessStepStatus
{
    Pass,
    Fail,
    Skipped,
    PrerequisiteMissing
}

public static class WhatsAppReadStrategies
{
    public const string DirectUiAutomation = "DirectUiAutomation";
    public const string SavedSelectors = "SavedSelectors";
    public const string WebViewDescendants = "WebViewDescendants";
    public const string NotificationExtraction = "NotificationExtraction";
    public const string ClipboardFallback = "ClipboardFallback";
    public const string KeyboardCompose = "KeyboardCompose";
    public const string OcrFallback = "OcrFallback";

    public static readonly string[] PriorityOrder =
    [
        SavedSelectors,
        DirectUiAutomation,
        WebViewDescendants,
        NotificationExtraction,
        KeyboardCompose,
        ClipboardFallback,
        OcrFallback
    ];
}

public sealed class WhatsAppSelectorRecord
{
    public string SelectorId { get; set; } = Guid.NewGuid().ToString("N");
    public string Purpose { get; set; } = string.Empty;
    public string SelectorJson { get; set; } = "{}";
    public string WhatsAppVersion { get; set; } = "unknown";
    public int SuccessCount { get; set; }
    public int FailureCount { get; set; }
    public DateTime? LastSuccessUtc { get; set; }
    public double Confidence { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}

public sealed class WhatsAppReadResult
{
    public bool Success { get; init; }
    public string StrategyUsed { get; init; } = string.Empty;
    public string? SelectorUsed { get; init; }
    public string? Content { get; init; }
    public string? FailureReason { get; init; }
}

public sealed class ChatPrerequisiteResult
{
    public bool IsMet { get; init; }
    public bool ChatOpen { get; init; }
    public bool ConversationSelected { get; init; }
    public bool InputVisible { get; init; }
    public string Message { get; init; } = string.Empty;

    public ChatPrerequisiteResult With(bool? isMet = null, bool? chatOpen = null, bool? conversationSelected = null, bool? inputVisible = null) =>
        new()
        {
            IsMet = isMet ?? IsMet,
            ChatOpen = chatOpen ?? ChatOpen,
            ConversationSelected = conversationSelected ?? ConversationSelected,
            InputVisible = inputVisible ?? InputVisible,
            Message = Message
        };
}

public sealed class WhatsAppSandboxResult
{
    public bool Success { get; init; }
    public string Operation { get; init; } = string.Empty;
    public string Message { get; init; } = string.Empty;
    public string? StrategyUsed { get; init; }
    public string? SelectorUsed { get; init; }
    public double DurationMs { get; init; }
}

public sealed class WhatsAppConnectorAnalyticsReport
{
    public double ReadSuccessRate { get; init; }
    public double WriteSuccessRate { get; init; }
    public double VerifySuccessRate { get; init; }
    public double UnreadDetectionAccuracy { get; init; }
    public double InputDetectionAccuracy { get; init; }
    public double OverallHarnessRate { get; init; }
    public IReadOnlyList<StrategyMetric> StrategyMetrics { get; init; } = [];
    public string Summary { get; init; } = string.Empty;
}

public sealed class StrategyMetric
{
    public string StrategyName { get; init; } = string.Empty;
    public int SuccessCount { get; init; }
    public int FailureCount { get; init; }
    public double SuccessRate => SuccessCount + FailureCount == 0 ? 0 : SuccessCount * 100.0 / (SuccessCount + FailureCount);
}

public sealed class CapturedAppNotification
{
    public string NotificationId { get; init; } = string.Empty;
    public string ApplicationName { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public string Message { get; init; } = string.Empty;
    public DateTime ReceivedAtUtc { get; init; }
    public string? Sender { get; init; }
    public string? Preview { get; init; }
}
