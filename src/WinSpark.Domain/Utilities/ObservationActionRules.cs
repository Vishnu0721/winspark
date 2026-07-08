using WinSpark.Domain.Enums;
using WinSpark.Domain.Models.Connectors;

namespace WinSpark.Domain.Utilities;

/// <summary>
/// Filters which snapshot labels and tabs are safe to offer as user actions.
/// </summary>
public static class ObservationActionRules
{
    private static readonly HashSet<string> BrowserTabNoise = new(StringComparer.OrdinalIgnoreCase)
    {
        "New tab",
        "Close",
        "Close tab",
        "Tab groups",
        "Search tabs",
        "Manage tabs",
        "Chrome",
        "Google Chrome"
    };

    private static readonly HashSet<string> ControlNoise = new(StringComparer.OrdinalIgnoreCase)
    {
        "Close",
        "Minimize",
        "Minimise",
        "Maximize",
        "Restore",
        "Ribbon",
        "Title Bar",
        "System",
        "Menu Bar",
        "Status Bar",
        "Application",
        "Chrome Legacy Window",
        "Address and search bar",
        "Search Google or type a URL",
        "Reload",
        "Back",
        "Forward",
        "Home",
        "Bookmarks",
        "Settings",
        "New tab",
        "Ask Google",
        "Bookmark this tab",
        "View site information",
        "Hide navigation pane",
        "More apps",
        "My Day",
        "Notifications",
        "Word",
        "Excel",
        "PowerPoint",
        "File",
        "New"
    };

    public static bool IsInvokableBrowserTab(string? title)
    {
        if (string.IsNullOrWhiteSpace(title))
            return false;

        var trimmed = title.Trim();
        if (trimmed.Length < 2 || trimmed.Length > 120)
            return false;

        if (BrowserTabNoise.Contains(trimmed))
            return false;

        if (BrowserTitleRules.LooksLikeUrl(trimmed) ||
            trimmed.Contains("address", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Contains("search or enter", StringComparison.OrdinalIgnoreCase))
            return false;

        return true;
    }

    public static bool IsInvokableControlLabel(string? label)
    {
        if (string.IsNullOrWhiteSpace(label))
            return false;

        var trimmed = label.Trim();
        if (trimmed.Length < 2 || trimmed.Length > 80)
            return false;

        if (ControlNoise.Contains(trimmed))
            return false;

        if (ControlNoise.Contains(ExtractInvokeLabel(trimmed)))
            return false;

        if (trimmed.All(c => !char.IsLetterOrDigit(c) && !char.IsWhiteSpace(c)))
            return false;

        return true;
    }

    public static string ExtractInvokeLabel(string displayLabel)
    {
        if (string.IsNullOrWhiteSpace(displayLabel))
            return string.Empty;

        var trimmed = displayLabel.Trim();
        var open = trimmed.IndexOf('(');
        if (open > 0)
            return trimmed[..open].Trim();

        return trimmed;
    }

    public static ObservationBrowserCommand ParseBrowserCommand(string? input)
    {
        var trimmed = (input ?? string.Empty).Trim();
        if (trimmed.Length == 0)
            return new ObservationBrowserCommand { Kind = ObservationBrowserCommandKind.Navigate };

        if (trimmed.StartsWith("click on ", StringComparison.OrdinalIgnoreCase))
        {
            return new ObservationBrowserCommand
            {
                Kind = ObservationBrowserCommandKind.ClickPageElement,
                Target = trimmed["click on ".Length..].Trim()
            };
        }

        if (trimmed.StartsWith("click ", StringComparison.OrdinalIgnoreCase))
        {
            return new ObservationBrowserCommand
            {
                Kind = ObservationBrowserCommandKind.ClickPageElement,
                Target = trimmed["click ".Length..].Trim()
            };
        }

        if (trimmed.StartsWith("tap ", StringComparison.OrdinalIgnoreCase))
        {
            return new ObservationBrowserCommand
            {
                Kind = ObservationBrowserCommandKind.ClickPageElement,
                Target = trimmed["tap ".Length..].Trim()
            };
        }

        if (trimmed.StartsWith("open ", StringComparison.OrdinalIgnoreCase))
        {
            var target = trimmed["open ".Length..].Trim();
            if (BrowserTitleRules.LooksLikeUrl(target) ||
                (target.Contains('.') && !target.Contains(' ')))
            {
                return new ObservationBrowserCommand
                {
                    Kind = ObservationBrowserCommandKind.Navigate,
                    Target = target
                };
            }

            return new ObservationBrowserCommand
            {
                Kind = ObservationBrowserCommandKind.ClickPageElement,
                Target = target
            };
        }

        if (trimmed.StartsWith("search ", StringComparison.OrdinalIgnoreCase))
        {
            return new ObservationBrowserCommand
            {
                Kind = ObservationBrowserCommandKind.Navigate,
                Target = trimmed["search ".Length..].Trim()
            };
        }

        if (trimmed.StartsWith("go to ", StringComparison.OrdinalIgnoreCase))
        {
            return new ObservationBrowserCommand
            {
                Kind = ObservationBrowserCommandKind.Navigate,
                Target = trimmed["go to ".Length..].Trim()
            };
        }

        return new ObservationBrowserCommand
        {
            Kind = ObservationBrowserCommandKind.Navigate,
            Target = trimmed
        };
    }

    public static bool IsPageContentLabel(string? label)
    {
        if (!IsInvokableControlLabel(label))
            return false;

        return !ControlNoise.Contains(ExtractInvokeLabel(label!));
    }

    public static IReadOnlyList<string> CollectQuickActions(IReadOnlyList<(string SectionTitle, IReadOnlyList<string> Items)> sections)
    {
        var results = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var (sectionTitle, items) in sections)
        {
            var includePageLabels = sectionTitle.Equals("Other visible labels", StringComparison.OrdinalIgnoreCase);
            if (!sectionTitle.Equals("Navigation", StringComparison.OrdinalIgnoreCase) &&
                !sectionTitle.Equals("Actions", StringComparison.OrdinalIgnoreCase) &&
                !includePageLabels)
            {
                continue;
            }

            foreach (var item in items)
            {
                if (includePageLabels)
                {
                    if (!IsPageContentLabel(item))
                        continue;
                }
                else if (!IsInvokableControlLabel(item))
                {
                    continue;
                }

                var invoke = ExtractInvokeLabel(item);
                if (seen.Add(invoke))
                    results.Add(invoke);
            }
        }

        return results.Take(12).ToList();
    }
}
