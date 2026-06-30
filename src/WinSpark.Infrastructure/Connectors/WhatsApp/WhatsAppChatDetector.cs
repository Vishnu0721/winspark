using System.Windows.Automation;
using WinSpark.Domain.Interfaces.Connectors;
using WinSpark.Domain.Models;
using WinSpark.Domain.Models.Connectors;
using WinSpark.Domain.Utilities;

namespace WinSpark.Infrastructure.Connectors.WhatsApp;

internal static class WhatsAppChatDetector
{
    private static ChatPrerequisiteResult? _cachedChatReady;
    private static DateTime _cachedAtUtc;
    private static long _cachedWindowHandle;

    public static void ClearChatReadyCache()
    {
        _cachedChatReady = null;
        _cachedWindowHandle = 0;
    }

    public static bool TryGetCachedChatReady(long windowHandle, out ChatPrerequisiteResult result)
    {
        if (_cachedChatReady is { IsMet: true } cached &&
            _cachedWindowHandle == windowHandle &&
            (DateTime.UtcNow - _cachedAtUtc).TotalSeconds <= 30)
        {
            result = cached;
            return true;
        }

        result = new ChatPrerequisiteResult();
        return false;
    }

    public static void CacheChatReady(long windowHandle, ChatPrerequisiteResult result)
    {
        if (!result.IsMet)
            return;

        _cachedChatReady = result;
        _cachedWindowHandle = windowHandle;
        _cachedAtUtc = DateTime.UtcNow;
    }

    public static bool IsGenericWhatsAppTitle(string? title)
    {
        if (string.IsNullOrWhiteSpace(title))
            return true;

        var trimmed = title.Trim();
        if (trimmed.Equals("WhatsApp", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Equals("WhatsApp Desktop", StringComparison.OrdinalIgnoreCase))
            return true;

        var chat = WhatsAppUiAutomation.ExtractConversationTitle(trimmed);
        if (WhatsAppChatNameRules.IsSystemOrListViewTitle(chat))
            return true;

        return chat.Equals("WhatsApp", StringComparison.OrdinalIgnoreCase) ||
               chat.Equals("WhatsApp Desktop", StringComparison.OrdinalIgnoreCase);
    }

    public static bool HasActiveConversation(string windowTitle, bool composeInputFound) =>
        !IsGenericWhatsAppTitle(windowTitle) || composeInputFound;

    internal sealed class UiProbe
    {
        public bool NamedChat { get; init; }
        public bool ComposeInputVisible { get; init; }
        public bool WebViewLoaded { get; init; }
        public int MessageNodes { get; init; }
        public string ConversationTitle { get; init; } = string.Empty;
    }

    public static UiProbe ProbeUi(WindowInfo window)
    {
        var root = AutomationElement.FromHandle(new IntPtr(window.Handle));
        if (root is null)
            return new UiProbe();

        var state = WhatsAppUiAutomation.ReadUiState(root, window.Title);
        var compose = WhatsAppUiAutomation.FindComposeInput(root);
        return new UiProbe
        {
            NamedChat = !IsGenericWhatsAppTitle(window.Title),
            ComposeInputVisible = compose is not null || state.InputAvailable,
            WebViewLoaded = WhatsAppUiAutomation.HasWebView(root),
            MessageNodes = state.Messages.Count,
            ConversationTitle = state.ConversationTitle
        };
    }

    public static async Task<ChatPrerequisiteResult> EvaluateAsync(
        WindowInfo window,
        IWhatsAppReadStrategy readStrategy,
        INotificationMonitorConnector notificationMonitor,
        UiProbe ui,
        CancellationToken cancellationToken)
    {
        if (TryGetCachedChatReady(window.Handle, out var cached))
            return cached;

        var evidence = new List<string>();
        var genericTitle = IsGenericWhatsAppTitle(window.Title);
        var composeFound = ui.ComposeInputVisible;
        var meaningfulRead = false;

        if (!genericTitle)
        {
            evidence.Add($"chat: {ui.ConversationTitle}");
        }

        if (composeFound)
            evidence.Add("compose input detected");

        if (ui.MessageNodes > 0)
            evidence.Add($"{ui.MessageNodes} message node(s)");

        if (ui.WebViewLoaded)
            evidence.Add("WebView loaded");

        if (window.IsActive)
            evidence.Add("window active");

        var notifications = await notificationMonitor.GetWhatsAppNotificationsAsync(10, cancellationToken).ConfigureAwait(false);
        if (notifications.Count > 0)
            evidence.Add($"{notifications.Count} notification(s)");

        try
        {
            var read = await readStrategy.ReadMessagesAsync(window.Handle, cancellationToken).ConfigureAwait(false);
            if (read.Success && WhatsAppUiAutomation.IsMeaningfulMessageContent(read.Content))
            {
                meaningfulRead = true;
                evidence.Add($"read via {read.StrategyUsed}");
            }
        }
        catch { /* probe only */ }

        try
        {
            var input = await readStrategy.FindInputAsync(window.Handle, cancellationToken).ConfigureAwait(false);
            if (input.Success)
            {
                composeFound = true;
                evidence.Add($"input via {input.StrategyUsed}");
            }
        }
        catch { /* probe only */ }

        var keyboardReady = ui.WebViewLoaded &&
                            WhatsAppKeyboardAutomation.IsAvailable(window.Handle, ui.WebViewLoaded);

        if (keyboardReady && !composeFound)
        {
            composeFound = true;
            evidence.Add("keyboard compose path");
        }

        var conversationSelected = !genericTitle || meaningfulRead || notifications.Count > 0;
        var chatOpen = HasActiveConversation(window.Title, composeFound) ||
                       (ui.WebViewLoaded && conversationSelected) ||
                       (ui.WebViewLoaded && window.IsActive && keyboardReady);

        var isMet = chatOpen && (composeFound || !genericTitle || keyboardReady);

        var detail = evidence.Count == 0 ? "no signals" : string.Join("; ", evidence);
        var result = new ChatPrerequisiteResult
        {
            IsMet = isMet,
            ChatOpen = chatOpen,
            ConversationSelected = conversationSelected,
            InputVisible = composeFound,
            Message = isMet
                ? $"Chat ready — {detail}"
                : genericTitle
                    ? $"No chat open — select a conversation in WhatsApp. Detected: {detail}"
                    : $"Open a conversation before running harness. Detected: {detail}"
        };

        if (isMet)
            CacheChatReady(window.Handle, result);

        return result;
    }

    public static string ResolveContactName(string windowTitle, string? notificationSender)
    {
        var fromTitle = WhatsAppUiAutomation.ExtractConversationTitle(windowTitle);
        if (!IsGenericWhatsAppTitle(fromTitle) && !string.IsNullOrWhiteSpace(fromTitle))
            return fromTitle;

        if (!string.IsNullOrWhiteSpace(notificationSender) &&
            !notificationSender.Equals("WhatsApp", StringComparison.OrdinalIgnoreCase))
            return notificationSender;

        return "WhatsApp";
    }
}
