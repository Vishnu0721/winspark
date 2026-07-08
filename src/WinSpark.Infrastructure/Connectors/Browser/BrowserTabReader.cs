using System.Windows.Automation;
using WinSpark.Domain.Models.Connectors;
using WinSpark.Domain.Utilities;

namespace WinSpark.Infrastructure.Connectors.Browser;

internal static class BrowserTabReader
{
    private const int MaxTabs = 24;

    internal static IReadOnlyList<BrowserTabInfo> TryReadTabs(long windowHandle)
    {
        if (windowHandle <= 0)
            return [];

        try
        {
            var element = AutomationElement.FromHandle(new IntPtr(windowHandle));
            if (element is null)
                return [];

            var tabs = new List<BrowserTabInfo>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            AutomationElementCollection? matches;
            try
            {
                matches = element.FindAll(
                    TreeScope.Descendants,
                    new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.TabItem));
            }
            catch
            {
                return [];
            }

            foreach (AutomationElement tab in matches)
            {
                if (tabs.Count >= MaxTabs)
                    break;

                if (SafeGetBool(() => tab.Current.IsOffscreen))
                    continue;

                var name = SafeGet(() => tab.Current.Name);
                if (!ObservationActionRules.IsInvokableBrowserTab(name))
                    continue;

                var title = name!.Trim();
                if (!seen.Add(title))
                    continue;

                var selected = IsTabSelected(tab);
                tabs.Add(new BrowserTabInfo
                {
                    Title = title,
                    IsSelected = selected
                });
            }

            return tabs;
        }
        catch
        {
            return [];
        }
    }

    private static bool IsTabSelected(AutomationElement tab)
    {
        try
        {
            if (tab.TryGetCurrentPattern(SelectionItemPattern.Pattern, out var pattern) &&
                pattern is SelectionItemPattern selection)
            {
                return selection.Current.IsSelected;
            }
        }
        catch
        {
            // Pattern unavailable.
        }

        return false;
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
