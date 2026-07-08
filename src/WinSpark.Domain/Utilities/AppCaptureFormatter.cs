using WinSpark.Domain.Enums;
using WinSpark.Domain.Models.Connectors;

namespace WinSpark.Domain.Utilities;

public static class AppCaptureFormatter
{
    private static readonly HashSet<string> SharedNoise = new(StringComparer.OrdinalIgnoreCase)
    {
        "Ribbon",
        "Title Bar",
        "System",
        "Menu Bar",
        "Status Bar",
        "Application",
        "Close",
        "Minimize",
        "Maximize",
        "Restore"
    };

    private static readonly HashSet<string> OutlookNavigation = new(StringComparer.OrdinalIgnoreCase)
    {
        "Inbox",
        "Sent Items",
        "Drafts",
        "Deleted Items",
        "Junk Email",
        "Archive",
        "Calendar",
        "People",
        "Tasks",
        "Notes",
        "Mail",
        "Folders",
        "Favorites"
    };

    private static readonly HashSet<string> ExplorerNavigation = new(StringComparer.OrdinalIgnoreCase)
    {
        "Quick access",
        "This PC",
        "Desktop",
        "Downloads",
        "Documents",
        "Pictures",
        "Music",
        "Videos",
        "Home",
        "Gallery",
        "OneDrive"
    };

    private static readonly HashSet<string> EditorNavigation = new(StringComparer.OrdinalIgnoreCase)
    {
        "Explorer",
        "Search",
        "Source Control",
        "Run and Debug",
        "Extensions",
        "Open Editors",
        "Outline",
        "Timeline",
        "Problems",
        "Output",
        "Terminal",
        "Debug Console"
    };

    private static readonly HashSet<string> WpsNavigation = new(StringComparer.OrdinalIgnoreCase)
    {
        "Home",
        "Insert",
        "Page Layout",
        "Formulas",
        "Data",
        "Review",
        "View",
        "PivotTable",
        "Chart",
        "Conditional Formatting"
    };

    public static BrowserCaptureReport Format(
        AppObservationKind kind,
        IReadOnlyList<string> rawTokens,
        string? headline,
        string? context)
    {
        var tokens = NormalizeTokens(rawTokens);
        var resolvedHeadline = string.IsNullOrWhiteSpace(headline) ? "Application window" : headline.Trim();
        var navigation = BuildNavigationItems(kind, tokens);
        var actions = tokens
            .Where(t => IsActionLabel(kind, t))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(6)
            .ToList();

        var used = new HashSet<string>(navigation, StringComparer.OrdinalIgnoreCase);
        used.UnionWith(actions);

        var highlights = tokens
            .Where(t => !used.Contains(t))
            .Where(t => t.Length >= 3)
            .Where(t => !IsNoise(t))
            .Take(10)
            .ToList();

        var sections = new List<BrowserCaptureSection>();
        if (navigation.Count > 0)
        {
            sections.Add(new BrowserCaptureSection
            {
                Title = "Navigation",
                Items = navigation
            });
        }

        if (actions.Count > 0)
        {
            sections.Add(new BrowserCaptureSection
            {
                Title = "Actions",
                Items = actions
            });
        }

        if (highlights.Count > 0)
        {
            sections.Add(new BrowserCaptureSection
            {
                Title = kind == AppObservationKind.Explorer ? "Visible items" : "Other visible labels",
                Items = highlights
            });
        }

        return new BrowserCaptureReport
        {
            Headline = resolvedHeadline,
            Sections = sections,
            FormattedSummary = BuildFormattedSummary(resolvedHeadline, sections, context)
        };
    }

    private static List<string> NormalizeTokens(IReadOnlyList<string> rawTokens)
    {
        var results = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var raw in rawTokens)
        {
            if (string.IsNullOrWhiteSpace(raw))
                continue;

            foreach (var piece in SplitToken(raw))
            {
                var trimmed = piece.Trim();
                if (trimmed.Length < 2 || IsNoise(trimmed))
                    continue;

                if (seen.Add(trimmed))
                    results.Add(trimmed);
            }
        }

        return results;
    }

    private static IEnumerable<string> SplitToken(string raw)
    {
        if (raw.Contains('\n', StringComparison.Ordinal) || raw.Contains('\r', StringComparison.Ordinal))
        {
            foreach (var line in raw.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
            {
                var trimmed = line.Trim();
                if (!string.IsNullOrWhiteSpace(trimmed))
                    yield return trimmed;
            }

            yield break;
        }

        yield return raw.Trim();
    }

    private static List<string> BuildNavigationItems(AppObservationKind kind, List<string> tokens)
    {
        var labels = kind switch
        {
            AppObservationKind.Outlook => OutlookNavigation,
            AppObservationKind.Explorer => ExplorerNavigation,
            AppObservationKind.Wps => WpsNavigation,
            AppObservationKind.Cursor or AppObservationKind.VsCode => EditorNavigation,
            _ => new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        };

        return tokens
            .Where(t => labels.Contains(ExtractLabel(t)))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(12)
            .ToList();
    }

    private static bool IsActionLabel(AppObservationKind kind, string token)
    {
        return kind switch
        {
            AppObservationKind.Outlook => token.Equals("New Email", StringComparison.OrdinalIgnoreCase) ||
                                          token.Equals("Send", StringComparison.OrdinalIgnoreCase) ||
                                          token.Equals("Reply", StringComparison.OrdinalIgnoreCase),
            AppObservationKind.Explorer => token.Equals("New", StringComparison.OrdinalIgnoreCase) ||
                                           token.Equals("Copy", StringComparison.OrdinalIgnoreCase) ||
                                           token.Equals("Delete", StringComparison.OrdinalIgnoreCase),
            AppObservationKind.Wps => token.Equals("Save", StringComparison.OrdinalIgnoreCase) ||
                                      token.Equals("Open", StringComparison.OrdinalIgnoreCase) ||
                                      token.Equals("Find", StringComparison.OrdinalIgnoreCase) ||
                                      token.Equals("Sort", StringComparison.OrdinalIgnoreCase),
            AppObservationKind.Cursor or AppObservationKind.VsCode =>
                token.Equals("Run", StringComparison.OrdinalIgnoreCase) ||
                token.Equals("Save", StringComparison.OrdinalIgnoreCase) ||
                token.Equals("New File", StringComparison.OrdinalIgnoreCase),
            AppObservationKind.Notepad => token.Equals("Save", StringComparison.OrdinalIgnoreCase) ||
                                          token.Equals("Open", StringComparison.OrdinalIgnoreCase),
            _ => false
        };
    }

    private static string ExtractLabel(string token)
    {
        var open = token.IndexOf('(');
        return open > 0 ? token[..open].Trim() : token;
    }

    private static string BuildFormattedSummary(
        string headline,
        IReadOnlyList<BrowserCaptureSection> sections,
        string? context)
    {
        var lines = new List<string> { headline };
        if (!string.IsNullOrWhiteSpace(context) && context != headline)
            lines.Add(context);

        if (sections.Count == 0)
            return string.Join(Environment.NewLine, lines);

        foreach (var section in sections)
        {
            lines.Add(string.Empty);
            lines.Add(section.Title + ":");
            foreach (var item in section.Items)
                lines.Add("  • " + item);
        }

        return string.Join(Environment.NewLine, lines);
    }

    private static bool IsNoise(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length <= 1)
            return true;

        if (SharedNoise.Contains(value))
            return true;

        if (SharedNoise.Any(n => value.Contains(n, StringComparison.OrdinalIgnoreCase)))
            return true;

        if (value.All(char.IsDigit))
            return true;

        if (value.Length == 1 && !char.IsLetterOrDigit(value[0]))
            return true;

        return false;
    }
}
