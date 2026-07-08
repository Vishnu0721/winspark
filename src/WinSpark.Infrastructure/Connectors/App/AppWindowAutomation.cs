using System.Windows.Automation;
using System.Diagnostics;
using System.Linq;
using System.Text.RegularExpressions;
using WinSpark.Domain.Models.Connectors;
using WinSpark.Domain.Utilities;
using WinSpark.Infrastructure.Connectors.Automation;
using WinSpark.Infrastructure.Native;

namespace WinSpark.Infrastructure.Connectors.App;

internal static class AppWindowAutomation
{
    private static readonly Regex EmailRegex =
        new(@"[A-Z0-9._%+\-]+@[A-Z0-9.\-]+\.[A-Z]{2,}", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly ControlType[] AppControlTypes =
    [
        ControlType.Button,
        ControlType.Hyperlink,
        ControlType.ListItem,
        ControlType.MenuItem,
        ControlType.TreeItem,
        ControlType.TabItem,
        ControlType.SplitButton
    ];

    internal static bool TryInvokeControl(long windowHandle, string controlLabel)
    {
        if (windowHandle <= 0 || string.IsNullOrWhiteSpace(controlLabel))
            return false;

        var element = AutomationElement.FromHandle(new IntPtr(windowHandle));
        if (element is null)
            return false;

        var invokeLabel = ObservationActionRules.ExtractInvokeLabel(controlLabel);
        var target = FindInvokableControl(element, invokeLabel);
        if (target is null)
            return false;

        return AutomationElementInvoker.TryActivate(target);
    }

    internal static bool TryOpenLatestUnread(long windowHandle)
    {
        if (windowHandle <= 0)
            return false;

        var element = AutomationElement.FromHandle(new IntPtr(windowHandle));
        if (element is null)
            return false;

        // Prefer unread-filtered context when available.
        var unreadFilter = FindInvokableControl(element, "Unread");
        if (unreadFilter is not null)
            _ = AutomationElementInvoker.TryActivate(unreadFilter);

        Thread.Sleep(220);

        var unreadItem = FindUnreadMessageItem(element);
        if (unreadItem is null)
            return false;

        return AutomationElementInvoker.TryActivate(unreadItem);
    }

    internal static bool TryCreateDraft(string to, string subject, string body)
    {
        if (string.IsNullOrWhiteSpace(to) &&
            string.IsNullOrWhiteSpace(subject) &&
            string.IsNullOrWhiteSpace(body))
        {
            return false;
        }

        try
        {
            var query = new List<string>();
            if (!string.IsNullOrWhiteSpace(subject))
                query.Add("subject=" + Uri.EscapeDataString(subject.Trim()));
            if (!string.IsNullOrWhiteSpace(body))
                query.Add("body=" + Uri.EscapeDataString(body.Trim()));

            var toPart = string.IsNullOrWhiteSpace(to) ? string.Empty : to.Trim();
            var uri = "mailto:" + toPart;
            if (query.Count > 0)
                uri += "?" + string.Join("&", query);

            Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true });
            return true;
        }
        catch
        {
            return false;
        }
    }

    internal static bool TrySendDraftWithCtrlEnter(string to, string subject, string body)
    {
        if (!TryCreateDraft(to, subject, body))
            return false;

        Thread.Sleep(1000);
        return TrySendCtrlEnterToForegroundWindow();
    }

    internal static OutlookMailContext? TryCaptureSelectedOutlookMail(long windowHandle)
    {
        if (windowHandle <= 0)
            return null;

        var root = AutomationElement.FromHandle(new IntPtr(windowHandle));
        if (root is null)
            return null;

        var scope = FindOutlookReadingPane(root) ?? root;
        var labels = CollectVisibleLabels(scope, limit: 260);
        if (labels.Count < 8 && !ReferenceEquals(scope, root))
        {
            // Some Outlook builds expose partial reading-pane trees; merge with root as fallback.
            foreach (var extra in CollectVisibleLabels(root, limit: 260))
            {
                if (labels.Count >= 260)
                    break;
                if (!labels.Any(existing => existing.Equals(extra, StringComparison.OrdinalIgnoreCase)))
                    labels.Add(extra);
            }
        }
        if (labels.Count == 0)
            return null;

        var subject = TryExtractSubject(labels);
        var sender = TryExtractSender(labels);
        var senderEmail = ExtractEmail(sender);
        var received = TryExtractReceived(labels);
        var preview = TryExtractPreview(labels);

        var bodyCandidates = labels
            .Where(IsLikelyBodyLine)
            .Where(line => !line.Equals(subject, StringComparison.OrdinalIgnoreCase))
            .Take(5)
            .ToList();

        var bodySnippet = string.Join(" ", bodyCandidates);

        if (string.IsNullOrWhiteSpace(subject) &&
            string.IsNullOrWhiteSpace(sender) &&
            string.IsNullOrWhiteSpace(preview) &&
            string.IsNullOrWhiteSpace(bodySnippet))
        {
            return null;
        }

        return new OutlookMailContext
        {
            Subject = subject,
            Sender = sender,
            SenderEmail = senderEmail,
            Received = received,
            Preview = preview,
            BodySnippet = bodySnippet
        };
    }

    private static AutomationElement? FindOutlookReadingPane(AutomationElement root)
    {
        try
        {
            var toElement = root.FindFirst(
                TreeScope.Descendants,
                new PropertyCondition(AutomationElement.NameProperty, "To: You"));

            if (toElement is null)
            {
                var candidates = root.FindAll(
                    TreeScope.Descendants,
                    new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Text));
                foreach (AutomationElement c in candidates)
                {
                    var name = SafeGet(() => c.Current.Name);
                    if (!string.IsNullOrWhiteSpace(name) &&
                        (name.StartsWith("To:", StringComparison.OrdinalIgnoreCase) ||
                         name.StartsWith("From:", StringComparison.OrdinalIgnoreCase)))
                    {
                        toElement = c;
                        break;
                    }
                }
            }

            if (toElement is null)
                return null;

            var current = toElement;
            for (var i = 0; i < 6; i++)
            {
                var parent = TreeWalker.ControlViewWalker.GetParent(current);
                if (parent is null)
                    break;

                var type = parent.Current.ControlType;
                if (type == ControlType.Pane || type == ControlType.Document)
                    return parent;

                current = parent;
            }
        }
        catch
        {
            // Fallback to root.
        }

        return null;
    }

    private static AutomationElement? FindInvokableControl(AutomationElement root, string label)
    {
        foreach (var controlType in AppControlTypes)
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

        foreach (var controlType in AppControlTypes)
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
                if (SafeGetBool(() => match.Current.IsOffscreen))
                    continue;

                var name = SafeGet(() => match.Current.Name);
                var score = ScoreNameMatch(name, label);
                if (score <= 0 || score <= bestScore)
                    continue;

                best = match;
                bestScore = score;
            }
        }

        return best;
    }

    private static int ScoreNameMatch(string? name, string label)
    {
        if (string.IsNullOrWhiteSpace(name))
            return 0;

        if (!ObservationActionRules.IsInvokableControlLabel(name) &&
            !name.Equals(label, StringComparison.OrdinalIgnoreCase))
            return 0;

        if (name.Equals(label, StringComparison.OrdinalIgnoreCase))
            return 100;

        if (name.StartsWith(label + " (", StringComparison.OrdinalIgnoreCase))
            return 90;

        if (name.Contains(label, StringComparison.OrdinalIgnoreCase))
            return 75;

        return 0;
    }

    private static AutomationElement? FindUnreadMessageItem(AutomationElement root)
    {
        var kinds = new[] { ControlType.ListItem, ControlType.DataItem };
        AutomationElement? best = null;
        var bestScore = 0;

        foreach (var kind in kinds)
        {
            AutomationElementCollection? matches;
            try
            {
                matches = root.FindAll(
                    TreeScope.Descendants,
                    new PropertyCondition(AutomationElement.ControlTypeProperty, kind));
            }
            catch
            {
                continue;
            }

            foreach (AutomationElement match in matches)
            {
                if (SafeGetBool(() => match.Current.IsOffscreen))
                    continue;

                var name = SafeGet(() => match.Current.Name);
                if (string.IsNullOrWhiteSpace(name))
                    continue;

                var score = ScoreUnreadItem(name);
                if (score <= bestScore)
                    continue;

                best = match;
                bestScore = score;
            }
        }

        return bestScore > 0 ? best : null;
    }

    private static int ScoreUnreadItem(string label)
    {
        if (label.Contains("unread", StringComparison.OrdinalIgnoreCase))
            return 100;

        if (label.StartsWith("RE:", StringComparison.OrdinalIgnoreCase) &&
            label.Contains("(", StringComparison.Ordinal) &&
            label.Contains(")", StringComparison.Ordinal))
        {
            return 45;
        }

        return 0;
    }

    private static List<string> CollectVisibleLabels(AutomationElement root, int limit)
    {
        var results = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var types = new[] { ControlType.Text, ControlType.ListItem, ControlType.DataItem, ControlType.Hyperlink };

        foreach (var type in types)
        {
            AutomationElementCollection? matches;
            try
            {
                matches = root.FindAll(
                    TreeScope.Descendants,
                    new PropertyCondition(AutomationElement.ControlTypeProperty, type));
            }
            catch
            {
                continue;
            }

            foreach (AutomationElement match in matches)
            {
                if (results.Count >= limit)
                    return results;

                if (SafeGetBool(() => match.Current.IsOffscreen))
                    continue;

                var name = SafeGet(() => match.Current.Name);
                if (string.IsNullOrWhiteSpace(name))
                    continue;

                var trimmed = name.Trim();
                if (trimmed.Length < 2 || trimmed.Length > 240)
                    continue;

                if (ObservationActionRules.IsInvokableControlLabel(trimmed))
                    continue;

                if (seen.Add(trimmed))
                    results.Add(trimmed);
            }
        }

        return results;
    }

    private static string TryExtractSubject(IReadOnlyList<string> labels)
    {
        foreach (var label in labels)
        {
            if (label.StartsWith("Subject:", StringComparison.OrdinalIgnoreCase))
                return label["Subject:".Length..].Trim();
        }

        return labels
            .FirstOrDefault(l =>
                l.Length is >= 8 and <= 140 &&
                !l.Contains('@') &&
                !l.Contains("From:", StringComparison.OrdinalIgnoreCase) &&
                !l.Contains("To:", StringComparison.OrdinalIgnoreCase)) ?? string.Empty;
    }

    private static string TryExtractSender(IReadOnlyList<string> labels)
    {
        foreach (var label in labels)
        {
            if (label.StartsWith("From:", StringComparison.OrdinalIgnoreCase))
                return label["From:".Length..].Trim();
        }

        var value = labels.FirstOrDefault(l =>
            l.Contains('@') ||
            l.Contains(" via ", StringComparison.OrdinalIgnoreCase) ||
            l.Contains(" on behalf of ", StringComparison.OrdinalIgnoreCase)) ?? string.Empty;

        return value;
    }

    private static string TryExtractReceived(IReadOnlyList<string> labels)
    {
        foreach (var label in labels)
        {
            if (label.StartsWith("Received:", StringComparison.OrdinalIgnoreCase))
                return label["Received:".Length..].Trim();
        }

        return labels.FirstOrDefault(l =>
            l.Contains("AM", StringComparison.OrdinalIgnoreCase) ||
            l.Contains("PM", StringComparison.OrdinalIgnoreCase) ||
            l.Contains("Yesterday", StringComparison.OrdinalIgnoreCase) ||
            l.Contains("/", StringComparison.Ordinal)) ?? string.Empty;
    }

    private static string TryExtractPreview(IReadOnlyList<string> labels)
    {
        return labels.FirstOrDefault(IsLikelyBodyLine) ?? string.Empty;
    }

    private static string ExtractEmail(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return string.Empty;

        var match = EmailRegex.Match(text);
        return match.Success ? match.Value : string.Empty;
    }

    private static bool IsLikelyBodyLine(string line)
    {
        if (string.IsNullOrWhiteSpace(line))
            return false;

        if (line.Length < 20 || line.Length > 200)
            return false;

        if (line.StartsWith("From:", StringComparison.OrdinalIgnoreCase) ||
            line.StartsWith("To:", StringComparison.OrdinalIgnoreCase) ||
            line.StartsWith("Cc:", StringComparison.OrdinalIgnoreCase) ||
            line.StartsWith("Subject:", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return line.Any(char.IsLetter) && line.Contains(' ');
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

    private static bool TrySendCtrlEnterToForegroundWindow()
    {
        var foreground = NativeMethods.GetForegroundWindow();
        if (foreground == IntPtr.Zero || !WindowActionNativeMethods.IsWindow(foreground))
            return false;

        var inputs = new[]
        {
            CreateKeyInput(WindowActionNativeMethods.VK_CONTROL, keyUp: false),
            CreateKeyInput(WindowActionNativeMethods.VK_RETURN, keyUp: false),
            CreateKeyInput(WindowActionNativeMethods.VK_RETURN, keyUp: true),
            CreateKeyInput(WindowActionNativeMethods.VK_CONTROL, keyUp: true)
        };

        return WindowActionNativeMethods.SendInput(
            (uint)inputs.Length,
            inputs,
            System.Runtime.InteropServices.Marshal.SizeOf<WindowActionNativeMethods.INPUT>()) > 0;
    }

    private static WindowActionNativeMethods.INPUT CreateKeyInput(ushort key, bool keyUp)
    {
        return new WindowActionNativeMethods.INPUT
        {
            Type = WindowActionNativeMethods.INPUT_KEYBOARD,
            Data = new WindowActionNativeMethods.InputUnion
            {
                Keyboard = new WindowActionNativeMethods.KEYBDINPUT
                {
                    wVk = key,
                    dwFlags = keyUp ? WindowActionNativeMethods.KEYEVENTF_KEYUP : 0
                }
            }
        };
    }
}
