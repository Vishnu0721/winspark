namespace WinSpark.Domain.Models.Connectors;

public sealed class WhatsAppSidebarChatInfo
{
    public string ChatName { get; init; } = string.Empty;
    public int UnreadCount { get; init; }
    public int ClickScreenX { get; init; }
    public int ClickScreenY { get; init; }
}

public sealed class WhatsAppSidebarScanResult
{
    public bool Success { get; init; }
    public int UnreadChatCount { get; init; }
    public IReadOnlyList<WhatsAppSidebarChatInfo> Chats { get; init; } = [];
    public string Source { get; init; } = "OCR-Sidebar";
    public string? FailureReason { get; init; }
    public string RawOcrText { get; init; } = string.Empty;
    public bool FocusVerified { get; init; }
    public string? DiagnosticImagePath { get; init; }
}

public sealed class WhatsAppChatSwitchResult
{
    public bool Success { get; init; }
    public string ChatName { get; init; } = string.Empty;
    public string Strategy { get; init; } = string.Empty;
    public string? FailureReason { get; init; }
    public string ActiveConversationTitle { get; init; } = string.Empty;
}

/// <summary>
/// Optional controls for chat switching — used by auto-queue to avoid search/visible-row fallbacks.
/// </summary>
public sealed class WhatsAppChatSwitchOptions
{
    public int TrustedClickScreenX { get; init; }
    public int TrustedClickScreenY { get; init; }
    public bool StrictUnreadOnly { get; init; }

    public bool HasTrustedClickCoords => TrustedClickScreenX > 0 && TrustedClickScreenY > 0;
}
