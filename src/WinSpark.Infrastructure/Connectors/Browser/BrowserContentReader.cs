using System.Windows.Automation;
using WinSpark.Domain.Models.Connectors;
using WinSpark.Domain.Utilities;

namespace WinSpark.Infrastructure.Connectors.Browser;

internal static class BrowserContentReader
{
    private const int MaxControlScan = 64;
    private const int MaxDocumentChars = 1200;

    private static readonly ControlType[] NamedControlTypes =
    [
        ControlType.Hyperlink,
        ControlType.Button,
        ControlType.ListItem,
        ControlType.TabItem,
        ControlType.MenuItem,
        ControlType.Text
    ];

    internal static BrowserCaptureReport TryReadCaptureReport(long windowHandle, string? pageTitle, string? domain)
    {
        if (windowHandle <= 0)
            return EmptyReport(pageTitle, domain);

        try
        {
            var element = AutomationElement.FromHandle(new IntPtr(windowHandle));
            if (element is null)
                return EmptyReport(pageTitle, domain);

            var tokens = new List<string>();
            CollectNamedControls(element, tokens);
            if (tokens.Count < 8)
                CollectDocumentLines(element, tokens);

            return BrowserCaptureFormatter.Format(tokens, pageTitle, domain);
        }
        catch
        {
            return EmptyReport(pageTitle, domain);
        }
    }

    private static void CollectDocumentLines(AutomationElement root, List<string> tokens)
    {
        try
        {
            var documents = root.FindAll(
                TreeScope.Descendants,
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Document));

            var scanned = 0;
            foreach (AutomationElement doc in documents)
            {
                if (scanned++ >= 4)
                    break;

                if (SafeGetBool(() => doc.Current.IsOffscreen))
                    continue;

                var text = ReadDocumentText(doc);
                if (string.IsNullOrWhiteSpace(text))
                    continue;

                foreach (var line in text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
                {
                    var trimmed = line.Trim();
                    if (trimmed.Length >= 2)
                        tokens.Add(trimmed);
                }
            }
        }
        catch
        {
            // Document pattern unavailable for this page.
        }
    }

    private static void CollectNamedControls(AutomationElement root, List<string> tokens)
    {
        var scanned = 0;
        foreach (var controlType in NamedControlTypes)
        {
            AutomationElementCollection? matches = null;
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

            foreach (AutomationElement item in matches)
            {
                if (scanned++ >= MaxControlScan)
                    return;

                if (SafeGetBool(() => item.Current.IsOffscreen))
                    continue;

                var name = SafeGet(() => item.Current.Name);
                if (string.IsNullOrWhiteSpace(name))
                    continue;

                if (BrowserAddressBarReader.LooksLikeAddressBarText(name))
                    continue;

                if (name.Length is > 80)
                    continue;

                var trimmed = name.Trim();
                if (trimmed.Length < 2)
                    continue;

                tokens.Add(trimmed);
            }
        }
    }

    private static string? ReadDocumentText(AutomationElement element)
    {
        try
        {
            if (element.TryGetCurrentPattern(TextPattern.Pattern, out var pattern) &&
                pattern is TextPattern textPattern)
            {
                return textPattern.DocumentRange.GetText(MaxDocumentChars);
            }
        }
        catch
        {
            // Pattern not supported on this control.
        }

        return SafeGet(() => element.Current.Name);
    }

    private static BrowserCaptureReport EmptyReport(string? pageTitle, string? domain) =>
        BrowserCaptureFormatter.Format([], pageTitle, domain);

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
}
