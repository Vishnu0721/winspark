using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows.Automation;
using WinSpark.AI.Agents.Communication;
using WinSpark.Domain.Models.Connectors;

namespace WinSpark.Infrastructure.Connectors.WhatsApp;

internal static class WhatsAppUiAutomation
{
    public static UiState ReadUiState(AutomationElement root, string windowTitle)
    {
        var conversationTitle = ExtractConversationTitle(windowTitle);
        var unread = ExtractUnreadCount(root);
        if (unread == 0 && !string.IsNullOrWhiteSpace(windowTitle))
            unread = CommunicationWindowParser.ExtractUnreadCount(windowTitle);
        var composeInput = FindComposeInput(root);
        var messages = FindMessagesDirect(root).Where(IsMeaningfulMessageContent).ToList();
        var hasMessages = messages.Count > 0;
        var genericTitle = WhatsAppChatDetector.IsGenericWhatsAppTitle(windowTitle);

        var webViewLoaded = HasWebView(root);
        var state = genericTitle && composeInput is null
            ? webViewLoaded ? "WebView active — chat panel" : "No chat selected"
            : hasMessages
                ? composeInput is not null ? "Conversation Open" : "Chat Visible"
                : conversationTitle.Equals("WhatsApp", StringComparison.OrdinalIgnoreCase)
                    ? webViewLoaded ? "WebView active — chat panel" : "WhatsApp Open"
                    : "Conversation Open";

        return new UiState(state, conversationTitle, unread, composeInput is not null, messages, webViewLoaded);
    }

    public static bool HasWebView(AutomationElement root) =>
        FindFirst(root, e =>
        {
            var type = SafeGetControlType(e);
            var name = SafeGet(() => e.Current.Name) ?? string.Empty;
            var className = SafeGet(() => e.Current.ClassName) ?? string.Empty;
            return (type == ControlType.Pane || type == ControlType.Window) &&
                   (name.Contains("WebView", StringComparison.OrdinalIgnoreCase) ||
                    className.Contains("WebView", StringComparison.OrdinalIgnoreCase));
        }, 8) is not null;

    public static AutomationElement? FindInputDirect(AutomationElement root) =>
        FindInputWebView(root)
        ?? FindFirst(root, e =>
        {
            var type = SafeGetControlType(e);
            if (type == ControlType.Edit || type == ControlType.Document)
                return true;

            var autoId = SafeGet(() => e.Current.AutomationId) ?? string.Empty;
            var name = SafeGet(() => e.Current.Name) ?? string.Empty;
            return autoId.Contains("input", StringComparison.OrdinalIgnoreCase) ||
                   autoId.Contains("message", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Type a message", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("message", StringComparison.OrdinalIgnoreCase);
        }, 18);

    public static List<string> FindMessagesDirect(AutomationElement root)
    {
        var messages = new List<string>();
        CollectText(root, messages, 0, 16);
        var webViewMessages = FindMessagesWebView(root);
        messages.AddRange(webViewMessages);
        return messages.Where(m => m.Length > 1).Distinct().ToList();
    }

    public static List<string> FindMessagesWebView(AutomationElement root)
    {
        var messages = new List<string>();
        var webViews = FindAll(root, e =>
        {
            var type = SafeGetControlType(e);
            var name = SafeGet(() => e.Current.Name) ?? string.Empty;
            return type == ControlType.Pane && name.Contains("WebView", StringComparison.OrdinalIgnoreCase);
        }, 6);

        foreach (var webView in webViews)
            CollectText(webView, messages, 0, 20);

        if (messages.Count == 0)
            CollectText(root, messages, 0, 18);

        return messages.Where(m => m.Length > 1).Distinct().ToList();
    }

    public static AutomationElement? FindInputWebView(AutomationElement root)
    {
        var webViews = FindAll(root, e =>
        {
            var type = SafeGetControlType(e);
            var name = SafeGet(() => e.Current.Name) ?? string.Empty;
            return type == ControlType.Pane && name.Contains("WebView", StringComparison.OrdinalIgnoreCase);
        }, 6);

        foreach (var webView in webViews)
        {
            var input = FindFirst(webView, e =>
            {
                var type = SafeGetControlType(e);
                return type == ControlType.Edit || type == ControlType.Document;
            }, 16);
            if (input is not null)
                return input;
        }

        return null;
    }

    public static AutomationElement? FindBySelector(AutomationElement root, UiControlSelector selector)
    {
        return FindFirst(root, e =>
        {
            if (!string.IsNullOrWhiteSpace(selector.ControlType))
            {
                var type = SafeGetControlType(e);
                if (type is null || !type.ProgrammaticName.Contains(selector.ControlType, StringComparison.OrdinalIgnoreCase))
                    return false;
            }

            if (!string.IsNullOrWhiteSpace(selector.AutomationId))
            {
                var id = SafeGet(() => e.Current.AutomationId) ?? string.Empty;
                if (!id.Equals(selector.AutomationId, StringComparison.OrdinalIgnoreCase))
                    return false;
            }

            if (!string.IsNullOrWhiteSpace(selector.Name))
            {
                var name = SafeGet(() => e.Current.Name) ?? string.Empty;
                if (!name.Contains(selector.Name, StringComparison.OrdinalIgnoreCase))
                    return false;
            }

            return true;
        }, 18);
    }

    public static bool InsertText(AutomationElement input, string text)
    {
        try
        {
            input.SetFocus();
            if (input.TryGetCurrentPattern(ValuePattern.Pattern, out var pattern) && pattern is ValuePattern valuePattern)
            {
                valuePattern.SetValue(text);
                return true;
            }
        }
        catch { /* ignore */ }

        return false;
    }

    public static bool InvokeSend(AutomationElement root)
    {
        var sendButton = FindFirst(root, e =>
        {
            if (SafeGetControlType(e) != ControlType.Button)
                return false;
            var name = SafeGet(() => e.Current.Name) ?? string.Empty;
            return name.Contains("Send", StringComparison.OrdinalIgnoreCase);
        }, 14);

        if (sendButton is null)
            return false;

        try
        {
            if (sendButton.TryGetCurrentPattern(InvokePattern.Pattern, out var pattern) && pattern is InvokePattern invoke)
            {
                invoke.Invoke();
                return true;
            }
        }
        catch { /* ignore */ }

        return false;
    }

    public static string CaptureTreeSnapshot(AutomationElement root, int maxDepth = 6)
    {
        var nodes = new List<object>();
        CaptureNode(root, nodes, 0, maxDepth);
        return JsonSerializer.Serialize(nodes, new JsonSerializerOptions { WriteIndented = true });
    }

    private static void CaptureNode(AutomationElement element, List<object> nodes, int depth, int maxDepth)
    {
        if (depth > maxDepth)
            return;

        nodes.Add(new
        {
            depth,
            name = SafeGet(() => element.Current.Name),
            automationId = SafeGet(() => element.Current.AutomationId),
            controlType = SafeGetControlType(element)?.ProgrammaticName,
            patterns = SafeGetPatterns(element)
        });

        AutomationElementCollection? children = null;
        try { children = element.FindAll(TreeScope.Children, Condition.TrueCondition); }
        catch { return; }

        if (children is null)
            return;

        foreach (AutomationElement child in children)
            CaptureNode(child, nodes, depth + 1, maxDepth);
    }

    private static string SafeGetPatterns(AutomationElement element)
    {
        try { return string.Join(",", element.GetSupportedPatterns().Select(p => p.ProgrammaticName)); }
        catch { return string.Empty; }
    }

    public static int ExtractUnreadCount(AutomationElement root)
    {
        var badges = new List<string>();
        CollectText(root, badges, 0, 10);
        return CommunicationWindowParser.ExtractUnreadCount(string.Join(' ', badges));
    }

    public static string ExtractConversationTitle(string windowTitle)
    {
        var idx = windowTitle.IndexOf(" - WhatsApp", StringComparison.OrdinalIgnoreCase);
        var title = idx > 0 ? windowTitle[..idx].Trim() : windowTitle;

        // WhatsApp Desktop's raw HWND title is "(3) WhatsApp" (unread badge + app name,
        // no chat open) when there's no " - WhatsApp" suffix to strip above — without this,
        // that app-level title survives extraction looking like a real chat name and gets
        // misclassified as "a different chat is open" everywhere this title is compared.
        title = Regex.Replace(title, @"^\(\d+\+?\)\s*", string.Empty).Trim();

        return string.IsNullOrWhiteSpace(title) ? "WhatsApp" : title;
    }

    public static bool IsConversationOpen(string windowTitle, bool composeInputVisible)
    {
        if (!WhatsAppChatDetector.IsGenericWhatsAppTitle(windowTitle))
            return true;

        return composeInputVisible;
    }

    public static bool IsComposeInput(AutomationElement element)
    {
        var name = SafeGet(() => element.Current.Name) ?? string.Empty;
        if (name.Contains("Search", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("Search or start new chat", StringComparison.OrdinalIgnoreCase))
            return false;

        if (name.Contains("Type a message", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("Type your message", StringComparison.OrdinalIgnoreCase))
            return true;

        var type = SafeGetControlType(element);
        if (type != ControlType.Edit && type != ControlType.Document)
            return false;

        var autoId = SafeGet(() => element.Current.AutomationId) ?? string.Empty;
        return autoId.Contains("message", StringComparison.OrdinalIgnoreCase) ||
               autoId.Contains("input", StringComparison.OrdinalIgnoreCase);
    }

    public static AutomationElement? FindComposeInput(AutomationElement root)
    {
        var direct = FindFirst(root, IsComposeInput, 18);
        if (direct is not null)
            return direct;

        var deep = FindComposeInputDeep(root);
        if (deep is not null)
            return deep;

        var webViews = FindAll(root, e =>
        {
            var type = SafeGetControlType(e);
            var name = SafeGet(() => e.Current.Name) ?? string.Empty;
            return type == ControlType.Pane && name.Contains("WebView", StringComparison.OrdinalIgnoreCase);
        }, 10);

        foreach (var webView in webViews)
        {
            var input = FindFirst(webView, IsComposeInput, 20);
            if (input is not null)
                return input;
        }

        return null;
    }

    public static AutomationElement? FindComposeInputDeep(AutomationElement root)
    {
        try
        {
            var edit = root.FindFirst(TreeScope.Descendants,
                new OrCondition(
                    new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit),
                    new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Document)));
            if (edit is not null && IsComposeInput(edit))
                return edit;
        }
        catch { /* WebView may block descendants */ }

        return FindFirst(root, e =>
        {
            var className = SafeGet(() => e.Current.ClassName) ?? string.Empty;
            if (!className.Contains("Chrome", StringComparison.OrdinalIgnoreCase) &&
                !className.Contains("RenderWidget", StringComparison.OrdinalIgnoreCase))
                return false;
            return IsComposeInput(e);
        }, 24);
    }

    public static bool IsMeaningfulMessageContent(string? text)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Length < 2)
            return false;
        if (IsChromeUiNoise(text))
            return false;

        var trimmed = text.Trim();
        return trimmed is not ("Search" or "Chats" or "Updates" or "Channels" or "Communities"
            or "Starred" or "Settings" or "Archived" or "Search or start new chat");
    }

    private static bool IsChromeUiNoise(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return true;

        if (text is "WhatsApp" or "Chrome Legacy Window" or "WebView" or "Minimize" or "Maximize" or "Close")
            return true;

        var lower = text.ToLowerInvariant();
        return lower.Contains("input sink", StringComparison.Ordinal) ||
               lower.Contains("client input sink", StringComparison.Ordinal);
    }

    public static string? ReadInputText(AutomationElement input) => TryGetValue(input);

    private static void CollectText(AutomationElement element, List<string> messages, int depth, int maxDepth)
    {
        if (depth > maxDepth)
            return;

        var type = SafeGetControlType(element);
        if (type == ControlType.Text || type == ControlType.Document || type == ControlType.ListItem ||
            type == ControlType.Group || type == ControlType.Custom)
        {
            var text = TryGetValue(element) ?? SafeGet(() => element.Current.Name);
            if (!string.IsNullOrWhiteSpace(text) && IsMeaningfulMessageContent(text))
                messages.Add(text.Trim());
        }

        AutomationElementCollection? children = null;
        try { children = element.FindAll(TreeScope.Children, Condition.TrueCondition); }
        catch { return; }

        if (children is null)
            return;

        foreach (AutomationElement child in children)
            CollectText(child, messages, depth + 1, maxDepth);
    }

    private static string? TryGetValue(AutomationElement element)
    {
        try
        {
            if (element.TryGetCurrentPattern(ValuePattern.Pattern, out var pattern) && pattern is ValuePattern valuePattern)
                return valuePattern.Current.Value;
        }
        catch { /* ignore */ }
        return null;
    }

    private static AutomationElement? FindFirst(AutomationElement root, Func<AutomationElement, bool> predicate, int maxDepth)
    {
        var queue = new Queue<(AutomationElement Element, int Depth)>();
        queue.Enqueue((root, 0));

        while (queue.Count > 0)
        {
            var (element, depth) = queue.Dequeue();
            if (depth > maxDepth)
                continue;

            if (predicate(element))
                return element;

            AutomationElementCollection? children = null;
            try { children = element.FindAll(TreeScope.Children, Condition.TrueCondition); }
            catch { continue; }

            if (children is null)
                continue;

            foreach (AutomationElement child in children)
                queue.Enqueue((child, depth + 1));
        }

        return null;
    }

    private static List<AutomationElement> FindAll(AutomationElement root, Func<AutomationElement, bool> predicate, int maxDepth)
    {
        var results = new List<AutomationElement>();
        var queue = new Queue<(AutomationElement Element, int Depth)>();
        queue.Enqueue((root, 0));

        while (queue.Count > 0)
        {
            var (element, depth) = queue.Dequeue();
            if (depth > maxDepth)
                continue;

            if (predicate(element))
                results.Add(element);

            AutomationElementCollection? children = null;
            try { children = element.FindAll(TreeScope.Children, Condition.TrueCondition); }
            catch { continue; }

            if (children is null)
                continue;

            foreach (AutomationElement child in children)
                queue.Enqueue((child, depth + 1));
        }

        return results;
    }

    private static string? SafeGet(Func<string?> getter)
    {
        try { return getter(); }
        catch { return null; }
    }

    private static ControlType? SafeGetControlType(AutomationElement element)
    {
        try { return element.Current.ControlType; }
        catch { return null; }
    }

    internal sealed record UiState(
        string State,
        string ConversationTitle,
        int UnreadCount,
        bool InputAvailable,
        IReadOnlyList<string> Messages,
        bool WebViewLoaded = false);
}
