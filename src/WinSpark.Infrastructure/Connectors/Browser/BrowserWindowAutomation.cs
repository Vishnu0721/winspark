using System.Runtime.InteropServices;
using System.Windows.Automation;
using WinSpark.Domain.Utilities;
using WinSpark.Infrastructure.Connectors.Automation;
using WinSpark.Infrastructure.Native;

namespace WinSpark.Infrastructure.Connectors.Browser;

internal static class BrowserWindowAutomation
{
    internal sealed class ClickResult
    {
        public bool Success { get; init; }
        public string Message { get; init; } = string.Empty;
    }

    private sealed class MatchCandidate
    {
        public required AutomationElement Element { get; init; }
        public required string Name { get; init; }
        public required string ContextHint { get; init; }
        public required int Score { get; init; }
    }

    private static readonly ControlType[] PageClickTypes =
    [
        ControlType.ListItem,
        ControlType.Hyperlink,
        ControlType.Button,
        ControlType.DataItem,
        ControlType.Text,
        ControlType.TreeItem
    ];

    private static readonly ControlType[] ChromeControlTypes =
    [
        ControlType.Button,
        ControlType.Hyperlink,
        ControlType.ListItem,
        ControlType.MenuItem,
        ControlType.TabItem,
        ControlType.TreeItem
    ];

    internal static bool TrySelectTab(long windowHandle, string tabTitle)
    {
        if (windowHandle <= 0 || string.IsNullOrWhiteSpace(tabTitle))
            return false;

        var element = AutomationElement.FromHandle(new IntPtr(windowHandle));
        if (element is null)
            return false;

        var target = FindTab(element, tabTitle.Trim());
        if (target is null)
            return false;

        return AutomationElementInvoker.TryActivate(target);
    }

    internal static bool TryNavigate(long windowHandle, string urlOrSearch)
    {
        if (windowHandle <= 0 || string.IsNullOrWhiteSpace(urlOrSearch))
            return false;

        var element = AutomationElement.FromHandle(new IntPtr(windowHandle));
        if (element is null)
            return false;

        var addressBar = FindAddressBar(element);
        if (addressBar is null)
            return false;

        var query = NormalizeNavigationQuery(urlOrSearch.Trim());
        if (!TrySetValue(addressBar, query))
            return false;

        Thread.Sleep(80);
        return SendEnterKey();
    }

    internal static ClickResult TryClickPageElement(long windowHandle, string targetLabel)
    {
        if (windowHandle <= 0 || string.IsNullOrWhiteSpace(targetLabel))
        {
            return new ClickResult { Success = false, Message = "No Chrome window selected." };
        }

        var element = AutomationElement.FromHandle(new IntPtr(windowHandle));
        if (element is null)
        {
            return new ClickResult { Success = false, Message = "Could not access Chrome automation tree." };
        }

        var target = ObservationActionRules.ExtractInvokeLabel(targetLabel);
        if (string.IsNullOrWhiteSpace(target))
        {
            return new ClickResult { Success = false, Message = "Enter a valid label to click." };
        }

        var candidates = FindPageCandidates(element, target);
        if (candidates.Count == 0)
        {
            return new ClickResult
            {
                Success = false,
                Message = $"Could not find \"{target}\" in the current tab. Run Monitor to refresh labels."
            };
        }

        var bestScore = candidates[0].Score;
        var topCandidates = candidates
            .Where(c => c.Score == bestScore)
            .Take(3)
            .ToList();

        if (topCandidates.Count > 1)
        {
            var options = string.Join(", ", topCandidates.Select(c => $"{c.Name} [{c.ContextHint}]"));
            return new ClickResult
            {
                Success = false,
                Message = $"Multiple matches for \"{target}\": {options}. Use a more specific label from Actions."
            };
        }

        var match = topCandidates[0];
        var before = CaptureState(element, target);
        if (!AutomationElementInvoker.TryActivate(match.Element))
        {
            return new ClickResult
            {
                Success = false,
                Message = $"Could not click \"{target}\". Keep Chrome visible and try again."
            };
        }

        Thread.Sleep(450);
        var after = CaptureState(element, target);
        if (!HasClickEffect(before, after))
        {
            return new ClickResult
            {
                Success = false,
                Message = $"Click on \"{target}\" was sent, but page did not change. Choose a more specific action label."
            };
        }

        return new ClickResult
        {
            Success = true,
            Message = $"Clicked \"{target}\" in current tab."
        };
    }

    internal static bool TryInvokeControl(long windowHandle, string controlLabel)
    {
        if (windowHandle <= 0 || string.IsNullOrWhiteSpace(controlLabel))
            return false;

        var element = AutomationElement.FromHandle(new IntPtr(windowHandle));
        if (element is null)
            return false;

        var invokeLabel = ObservationActionRules.ExtractInvokeLabel(controlLabel);
        var target = FindChromeControl(element, invokeLabel);
        if (target is null)
            return false;

        return AutomationElementInvoker.TryActivate(target);
    }

    private static List<MatchCandidate> FindPageCandidates(AutomationElement root, string target)
    {
        var candidates = new List<MatchCandidate>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        try
        {
            var documents = root.FindAll(
                TreeScope.Descendants,
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Document));

            foreach (AutomationElement document in documents)
            {
                CollectCandidates(document, target, candidates, seen, chromeScope: false);
            }
        }
        catch
        {
            // Document search unavailable.
        }

        CollectCandidates(root, target, candidates, seen, chromeScope: true);

        return candidates
            .OrderByDescending(c => c.Score)
            .ToList();
    }

    private static void CollectCandidates(
        AutomationElement scope,
        string target,
        List<MatchCandidate> candidates,
        HashSet<string> seen,
        bool chromeScope)
    {
        foreach (var controlType in PageClickTypes)
        {
            AutomationElementCollection? matches;
            try
            {
                matches = scope.FindAll(
                    TreeScope.Descendants,
                    new PropertyCondition(AutomationElement.ControlTypeProperty, controlType));
            }
            catch
            {
                continue;
            }

            foreach (AutomationElement match in matches)
            {
                if (SafeGetBool(() => match.Current.IsOffscreen))
                    continue;

                if (chromeScope && IsBrowserChromeElement(match))
                    continue;

                var name = SafeGet(() => match.Current.Name);
                var score = ScoreNameMatch(name, target);
                if (score <= 0 || string.IsNullOrWhiteSpace(name))
                    continue;

                var context = BuildContextHint(match);
                var key = $"{name.Trim()}::{context}";
                if (!seen.Add(key))
                    continue;

                candidates.Add(new MatchCandidate
                {
                    Element = match,
                    Name = name.Trim(),
                    ContextHint = context,
                    Score = score
                });
            }
        }
    }

    private static string BuildContextHint(AutomationElement element)
    {
        var hints = new List<string>();
        var current = element;
        for (var depth = 0; depth < 4 && current is not null; depth++)
        {
            try
            {
                current = TreeWalker.ControlViewWalker.GetParent(current);
            }
            catch
            {
                break;
            }

            if (current is null)
                break;

            var name = SafeGet(() => current.Current.Name);
            if (string.IsNullOrWhiteSpace(name))
                continue;

            if (ObservationActionRules.IsPageContentLabel(name))
                hints.Add(name.Trim());

            if (hints.Count >= 2)
                break;
        }

        if (hints.Count == 0)
            return "page";

        return string.Join(" > ", hints);
    }

    private static bool IsBrowserChromeElement(AutomationElement element)
    {
        var current = element;
        for (var depth = 0; depth < 8 && current is not null; depth++)
        {
            var name = SafeGet(() => current.Current.Name);
            if (!string.IsNullOrWhiteSpace(name))
            {
                if (ObservationActionRules.IsInvokableControlLabel(name) == false &&
                    name.Contains("search", StringComparison.OrdinalIgnoreCase))
                    return true;

                if (name.Equals("Address and search bar", StringComparison.OrdinalIgnoreCase) ||
                    name.Equals("Search Google or type a URL", StringComparison.OrdinalIgnoreCase))
                    return true;
            }

            if (current.Current.ControlType == ControlType.TabItem)
                return true;

            try
            {
                current = TreeWalker.ControlViewWalker.GetParent(current);
            }
            catch
            {
                break;
            }
        }

        var label = SafeGet(() => element.Current.Name);
        return !ObservationActionRules.IsPageContentLabel(label);
    }

    private static int ScoreNameMatch(string? name, string target)
    {
        if (string.IsNullOrWhiteSpace(name))
            return 0;

        var trimmed = name.Trim();
        if (!ObservationActionRules.IsPageContentLabel(trimmed) &&
            !trimmed.Equals(target, StringComparison.OrdinalIgnoreCase))
        {
            return 0;
        }

        if (trimmed.Equals(target, StringComparison.OrdinalIgnoreCase))
            return 100;

        if (trimmed.StartsWith(target + " ", StringComparison.OrdinalIgnoreCase))
            return 80;

        if (trimmed.Contains(target, StringComparison.OrdinalIgnoreCase))
            return 60;

        return 0;
    }

    private static AutomationElement? FindTab(AutomationElement root, string tabTitle)
    {
        var exact = root.FindFirst(
            TreeScope.Descendants,
            new AndCondition(
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.TabItem),
                new PropertyCondition(AutomationElement.NameProperty, tabTitle)));
        if (exact is not null)
            return exact;

        AutomationElementCollection? tabs;
        try
        {
            tabs = root.FindAll(
                TreeScope.Descendants,
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.TabItem));
        }
        catch
        {
            return null;
        }

        AutomationElement? partial = null;
        foreach (AutomationElement tab in tabs)
        {
            var name = SafeGet(() => tab.Current.Name);
            if (string.IsNullOrWhiteSpace(name))
                continue;

            if (name.Equals(tabTitle, StringComparison.OrdinalIgnoreCase))
                return tab;

            if (name.Contains(tabTitle, StringComparison.OrdinalIgnoreCase) ||
                tabTitle.Contains(name, StringComparison.OrdinalIgnoreCase))
            {
                partial ??= tab;
            }
        }

        return partial;
    }

    private static AutomationElement? FindChromeControl(AutomationElement root, string label)
    {
        foreach (var controlType in ChromeControlTypes)
        {
            var exact = root.FindFirst(
                TreeScope.Descendants,
                new AndCondition(
                    new PropertyCondition(AutomationElement.ControlTypeProperty, controlType),
                    new PropertyCondition(AutomationElement.NameProperty, label)));
            if (exact is not null)
                return exact;
        }

        AutomationElement? best = null;
        var bestScore = 0;
        foreach (var controlType in ChromeControlTypes)
        {
            AutomationElementCollection? matches;
            try
            {
                matches = root.FindAll(
                    TreeScope.Descendants,
                    new PropertyCondition(AutomationElement.ControlTypeProperty, controlType));
            }
            catch
            {
                continue;
            }

            foreach (AutomationElement match in matches)
            {
                var name = SafeGet(() => match.Current.Name);
                var score = ScoreChromeControlMatch(name, label);
                if (score <= 0 || score <= bestScore)
                    continue;

                best = match;
                bestScore = score;
            }
        }

        return best;
    }

    private static int ScoreChromeControlMatch(string? name, string label)
    {
        if (string.IsNullOrWhiteSpace(name))
            return 0;

        if (name.Equals(label, StringComparison.OrdinalIgnoreCase))
            return 100;

        if (name.StartsWith(label + " (", StringComparison.OrdinalIgnoreCase))
            return 90;

        if (name.Contains(label, StringComparison.OrdinalIgnoreCase))
            return 70;

        return 0;
    }

    private static AutomationElement? FindAddressBar(AutomationElement root)
    {
        foreach (var name in BrowserAddressBarReader.ExactAddressBarNames)
        {
            var match = root.FindFirst(
                TreeScope.Descendants,
                new AndCondition(
                    new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit),
                    new PropertyCondition(AutomationElement.NameProperty, name)));
            if (match is not null)
                return match;
        }

        AutomationElementCollection? edits;
        try
        {
            edits = root.FindAll(
                TreeScope.Descendants,
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit));
        }
        catch
        {
            return null;
        }

        foreach (AutomationElement edit in edits)
        {
            var name = SafeGet(() => edit.Current.Name) ?? string.Empty;
            if (name.Contains("address", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("search", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("url", StringComparison.OrdinalIgnoreCase))
            {
                return edit;
            }
        }

        return null;
    }

    private static string NormalizeNavigationQuery(string query)
    {
        if (BrowserTitleRules.LooksLikeUrl(query) ||
            query.Contains('.') && !query.Contains(' '))
        {
            return query.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                   query.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
                ? query
                : "https://" + query;
        }

        return query;
    }

    private static bool TrySetValue(AutomationElement element, string value)
    {
        try
        {
            if (element.TryGetCurrentPattern(ValuePattern.Pattern, out var pattern) &&
                pattern is ValuePattern valuePattern)
            {
                valuePattern.SetValue(value);
                return true;
            }
        }
        catch
        {
            // Value pattern denied.
        }

        return false;
    }

    private static bool SendEnterKey()
    {
        var inputs = new[]
        {
            CreateKeyInput(WindowActionNativeMethods.VK_RETURN, keyUp: false),
            CreateKeyInput(WindowActionNativeMethods.VK_RETURN, keyUp: true)
        };

        return WindowActionNativeMethods.SendInput(
            (uint)inputs.Length,
            inputs,
            Marshal.SizeOf<WindowActionNativeMethods.INPUT>()) > 0;
    }

    private static WindowActionNativeMethods.INPUT CreateKeyInput(ushort virtualKey, bool keyUp)
    {
        return new WindowActionNativeMethods.INPUT
        {
            Type = WindowActionNativeMethods.INPUT_KEYBOARD,
            Data = new WindowActionNativeMethods.InputUnion
            {
                Keyboard = new WindowActionNativeMethods.KEYBDINPUT
                {
                    wVk = virtualKey,
                    dwFlags = keyUp ? WindowActionNativeMethods.KEYEVENTF_KEYUP : 0
                }
            }
        };
    }

    private static string? SafeGet(Func<string?> getter)
    {
        try
        {
            return getter();
        }
        catch
        {
            return null;
        }
    }

    private static bool SafeGetBool(Func<bool> getter)
    {
        try
        {
            return getter();
        }
        catch
        {
            return false;
        }
    }

    private sealed class PageState
    {
        public string Url { get; init; } = string.Empty;
        public string Title { get; init; } = string.Empty;
        public string Fingerprint { get; init; } = string.Empty;
    }

    private static PageState CaptureState(AutomationElement root, string target)
    {
        var url = BrowserAddressBarReader.TryRead(root.Current.NativeWindowHandle);
        var title = SafeGet(() => root.Current.Name) ?? string.Empty;
        var tokens = CaptureVisiblePageTokens(root, target);
        return new PageState
        {
            Url = url ?? string.Empty,
            Title = title,
            Fingerprint = string.Join(" | ", tokens)
        };
    }

    private static bool HasClickEffect(PageState before, PageState after)
    {
        if (!string.Equals(before.Url, after.Url, StringComparison.OrdinalIgnoreCase))
            return true;

        if (!string.Equals(before.Title, after.Title, StringComparison.OrdinalIgnoreCase))
            return true;

        if (!string.Equals(before.Fingerprint, after.Fingerprint, StringComparison.OrdinalIgnoreCase))
            return true;

        return false;
    }

    private static IReadOnlyList<string> CaptureVisiblePageTokens(AutomationElement root, string target)
    {
        var items = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var controlType in PageClickTypes)
        {
            AutomationElementCollection? matches;
            try
            {
                matches = root.FindAll(
                    TreeScope.Descendants,
                    new PropertyCondition(AutomationElement.ControlTypeProperty, controlType));
            }
            catch
            {
                continue;
            }

            foreach (AutomationElement match in matches)
            {
                if (items.Count >= 10)
                    return items;

                if (SafeGetBool(() => match.Current.IsOffscreen))
                    continue;

                var name = SafeGet(() => match.Current.Name);
                if (string.IsNullOrWhiteSpace(name) || !ObservationActionRules.IsPageContentLabel(name))
                    continue;

                var normalized = name.Trim();
                if (normalized.Equals(target, StringComparison.OrdinalIgnoreCase))
                    continue;

                if (seen.Add(normalized))
                    items.Add(normalized);
            }
        }

        return items;
    }
}
