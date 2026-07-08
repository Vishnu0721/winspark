using System.Windows.Automation;
using WinSpark.Domain.Utilities;
using WinSpark.Infrastructure.Native;

namespace WinSpark.Infrastructure.Connectors.Browser;

internal static class BrowserAddressBarReader
{
    private const int MaxEditScanCount = 24;

    internal static readonly string[] ExactAddressBarNames =
    [
        "Address and search bar",
        "Search Google or type a URL",
        "Search or enter web address",
        "Search with Google or enter address",
        "Address bar"
    ];

    internal static string? TryRead(long windowHandle)
    {
        if (windowHandle <= 0)
            return null;

        try
        {
            var element = AutomationElement.FromHandle(new IntPtr(windowHandle));
            if (element is null)
                return null;

            foreach (var name in ExactAddressBarNames)
            {
                var match = element.FindFirst(
                    TreeScope.Descendants,
                    new AndCondition(
                        new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit),
                        new PropertyCondition(AutomationElement.NameProperty, name)));

                var url = TryGetUrl(match);
                if (!string.IsNullOrWhiteSpace(url))
                    return url;
            }

            var edits = element.FindAll(
                TreeScope.Descendants,
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit));

            var scanned = 0;
            foreach (AutomationElement edit in edits)
            {
                if (scanned++ >= MaxEditScanCount)
                    break;

                if (SafeGetBool(() => edit.Current.IsOffscreen))
                    continue;

                var name = SafeGet(() => edit.Current.Name) ?? string.Empty;
                if (!name.Contains("address", StringComparison.OrdinalIgnoreCase) &&
                    !name.Contains("search", StringComparison.OrdinalIgnoreCase) &&
                    !name.Contains("url", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var url = TryGetUrl(edit);
                if (!string.IsNullOrWhiteSpace(url))
                    return url;
            }

            scanned = 0;
            foreach (AutomationElement edit in edits)
            {
                if (scanned++ >= MaxEditScanCount)
                    break;

                if (SafeGetBool(() => edit.Current.IsOffscreen))
                    continue;

                var url = TryGetUrl(edit);
                if (BrowserTitleRules.LooksLikeUrl(url))
                    return url;
            }
        }
        catch
        {
            return null;
        }

        return null;
    }

    internal static bool LooksLikeAddressBarText(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return false;

        return BrowserTitleRules.LooksLikeUrl(text) ||
               text.Contains("address", StringComparison.OrdinalIgnoreCase) ||
               text.Contains("search or enter", StringComparison.OrdinalIgnoreCase);
    }

    internal static bool IsForegroundWindow(long windowHandle)
    {
        if (windowHandle <= 0)
            return false;

        var foreground = NativeMethods.GetForegroundWindow();
        return foreground != IntPtr.Zero && foreground.ToInt64() == windowHandle;
    }

    private static string? TryGetUrl(AutomationElement? element)
    {
        if (element is null)
            return null;

        var value = TryGetValue(element);
        if (BrowserTitleRules.LooksLikeUrl(value))
            return NormalizeUrl(value!);

        var name = SafeGet(() => element.Current.Name);
        if (BrowserTitleRules.LooksLikeUrl(name))
            return NormalizeUrl(name!);

        return null;
    }

    private static string? TryGetValue(AutomationElement element)
    {
        try
        {
            if (element.TryGetCurrentPattern(ValuePattern.Pattern, out var pattern) &&
                pattern is ValuePattern valuePattern)
            {
                return valuePattern.Current.Value;
            }
        }
        catch
        {
            // Some controls deny value reads.
        }

        return SafeGet(() => element.Current.Name);
    }

    private static string NormalizeUrl(string value)
    {
        var trimmed = value.Trim();
        if (trimmed.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            return trimmed;

        if (BrowserTitleRules.ExtractHost(trimmed) is not null)
            return "https://" + trimmed;

        return trimmed;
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
}
