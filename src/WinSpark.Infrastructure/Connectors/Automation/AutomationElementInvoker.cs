using System.Windows.Automation;

namespace WinSpark.Infrastructure.Connectors.Automation;

internal static class AutomationElementInvoker
{
    internal static bool TryActivate(AutomationElement element)
    {
        if (element.Current.ControlType == ControlType.TabItem)
            return TrySelectTab(element);

        if (TrySelectionItem(element))
            return true;

        if (TryInvoke(element))
            return true;

        if (TryToggle(element))
            return true;

        if (TryExpand(element))
            return true;

        return false;
    }

    private static bool TrySelectTab(AutomationElement tab)
    {
        try
        {
            if (tab.TryGetCurrentPattern(SelectionItemPattern.Pattern, out var pattern) &&
                pattern is SelectionItemPattern selection)
            {
                selection.Select();
                return true;
            }
        }
        catch
        {
            // Select failed.
        }

        return TryInvoke(tab);
    }

    private static bool TrySelectionItem(AutomationElement element)
    {
        try
        {
            if (element.TryGetCurrentPattern(SelectionItemPattern.Pattern, out var pattern) &&
                pattern is SelectionItemPattern selection)
            {
                selection.Select();
                return true;
            }
        }
        catch
        {
            // Selection failed.
        }

        return false;
    }

    private static bool TryInvoke(AutomationElement element)
    {
        try
        {
            if (element.TryGetCurrentPattern(InvokePattern.Pattern, out var pattern) &&
                pattern is InvokePattern invoke)
            {
                invoke.Invoke();
                return true;
            }
        }
        catch
        {
            // Invoke failed.
        }

        return false;
    }

    private static bool TryToggle(AutomationElement element)
    {
        try
        {
            if (element.TryGetCurrentPattern(TogglePattern.Pattern, out var pattern) &&
                pattern is TogglePattern toggle)
            {
                toggle.Toggle();
                return true;
            }
        }
        catch
        {
            // Toggle failed.
        }

        return false;
    }

    private static bool TryExpand(AutomationElement element)
    {
        try
        {
            if (element.TryGetCurrentPattern(ExpandCollapsePattern.Pattern, out var pattern) &&
                pattern is ExpandCollapsePattern expand)
            {
                if (expand.Current.ExpandCollapseState == ExpandCollapseState.Collapsed)
                    expand.Expand();
                else
                    expand.Collapse();

                return true;
            }
        }
        catch
        {
            // Expand failed.
        }

        return false;
    }
}
