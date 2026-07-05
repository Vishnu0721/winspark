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

    /// <summary>Screen coords of the sidebar/search row that was clicked to open the chat (0 when unknown, e.g. typed search).</summary>
    public int ClickScreenX { get; init; }
    public int ClickScreenY { get; init; }
}

/// <summary>
/// Optional controls for chat switching — used by auto-queue to avoid search/visible-row fallbacks.
/// </summary>
public sealed class WhatsAppChatSwitchOptions
{
    public int TrustedClickScreenX { get; init; }
    public int TrustedClickScreenY { get; init; }
    public bool StrictUnreadOnly { get; init; }
    public bool RequireVerifiedChatOpen { get; init; }
    /// <summary>When true, search fallback is skipped unless the group was found via sidebar OCR.</summary>
    public bool RequireSidebarOcrMatch { get; init; }
    /// <summary>When true, never open WhatsApp search — sidebar OCR / trusted coords only.</summary>
    public bool SkipSearchFallback { get; init; }
    /// <summary>When true with trusted coords, do not scan sidebar or prefer unread rows after the trusted click.</summary>
    public bool SkipSidebarScanFallback { get; init; }
    /// <summary>Skip sidebar OCR/unread scans and open the chat via WhatsApp search only.</summary>
    public bool SearchFallbackOnly { get; init; }
    /// <summary>Fetch-Webhook: do not restore previous foreground after switch (send keeps WhatsApp focused).</summary>
    public bool SuppressForegroundRestore { get; init; }
    /// <summary>Fetch-Webhook: header crop verify only — no scroll or full-window OCR during switch.</summary>
    public bool MinimalVerification { get; init; }
    /// <summary>Verify/send gate: do not report success until the message compose box is visible.</summary>
    public bool RequireComposeReady { get; init; }

    public bool HasTrustedClickCoords => TrustedClickScreenX > 0 && TrustedClickScreenY > 0;
}
