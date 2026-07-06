using WinSpark.Domain.Models.Connectors;

namespace WinSpark.Domain.Utilities;

public static class BrowserCaptureFormatter
{
    private static readonly HashSet<string> NoisePhrases = new(StringComparer.OrdinalIgnoreCase)
    {
        "Skip to content",
        "Using Gmail with screen readers",
        "Keyboard shortcuts",
        "Google Account",
        "Search mail",
        "Search",
        "Main menu",
        "Show more messages",
        "Refresh",
        "Chrome Legacy Window",
        "Address and search bar"
    };

    private static readonly HashSet<string> NavigationLabels = new(StringComparer.OrdinalIgnoreCase)
    {
        "Inbox",
        "Starred",
        "Snoozed",
        "Sent",
        "Drafts",
        "Spam",
        "Trash",
        "All Mail",
        "Important",
        "Scheduled",
        "Categories",
        "Social",
        "Updates",
        "Forums",
        "Promotions",
        "Labels",
        "Compose",
        "Gmail",
        "Chat",
        "Meet",
        "Home",
        "Bookmarks",
        "History",
        "Downloads",
        "Settings"
    };

    public static BrowserCaptureReport Format(
        IReadOnlyList<string> rawTokens,
        string? pageTitle,
        string? domain)
    {
        var tokens = NormalizeTokens(rawTokens);
        var headline = BuildHeadline(pageTitle, domain, tokens);
        var navigation = BuildNavigationItems(tokens);
        var actions = tokens
            .Where(t => t.Equals("Compose", StringComparison.OrdinalIgnoreCase) ||
                        t.Equals("New tab", StringComparison.OrdinalIgnoreCase) ||
                        t.Equals("Reload", StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(6)
            .ToList();

        var used = new HashSet<string>(navigation, StringComparer.OrdinalIgnoreCase);
        used.UnionWith(actions);

        var highlights = tokens
            .Where(t => !used.Contains(t))
            .Where(t => t.Length >= 4)
            .Where(t => !IsNoise(t))
            .Take(8)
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
                Title = "Other visible labels",
                Items = highlights
            });
        }

        return new BrowserCaptureReport
        {
            Headline = headline,
            Sections = sections,
            FormattedSummary = BuildFormattedSummary(headline, sections)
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

        return MergeUnreadCounts(results)
            .Where(t => !IsOrphanDigitToken(t))
            .Where(t => !IsIconPlaceholder(t))
            .ToList();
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

    private static List<string> MergeUnreadCounts(List<string> tokens)
    {
        var merged = new List<string>();
        for (var i = 0; i < tokens.Count; i++)
        {
            var current = tokens[i];
            if (NavigationLabels.Contains(current) &&
                i + 1 < tokens.Count &&
                int.TryParse(tokens[i + 1], out var count) &&
                count > 0)
            {
                merged.Add($"{current} ({count})");
                i++;
                continue;
            }

            merged.Add(current);
        }

        return merged;
    }

    private static List<string> BuildNavigationItems(List<string> tokens)
    {
        return tokens
            .Where(t => NavigationLabels.Contains(ExtractLabel(t)) ||
                        t.StartsWith("Inbox (", StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(12)
            .ToList();
    }

    private static string ExtractLabel(string token)
    {
        var open = token.IndexOf('(');
        return open > 0 ? token[..open].Trim() : token;
    }

    private static string BuildHeadline(string? pageTitle, string? domain, List<string> tokens)
    {
        if (!string.IsNullOrWhiteSpace(pageTitle) && !pageTitle.Equals("Unknown page", StringComparison.OrdinalIgnoreCase))
            return pageTitle.Trim();

        if (!string.IsNullOrWhiteSpace(domain))
            return domain.Trim();

        return tokens.FirstOrDefault() ?? "Browser page";
    }

    private static string BuildFormattedSummary(string headline, IReadOnlyList<BrowserCaptureSection> sections)
    {
        if (sections.Count == 0)
            return headline;

        var lines = new List<string> { headline };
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
        if (string.IsNullOrWhiteSpace(value))
            return true;

        if (value.Length <= 2)
            return true;

        if (NoisePhrases.Contains(value))
            return true;

        if (NoisePhrases.Any(n => value.Contains(n, StringComparison.OrdinalIgnoreCase)))
            return true;

        return false;
    }

    private static bool IsOrphanDigitToken(string value) =>
        value.All(char.IsDigit);

    private static bool IsIconPlaceholder(string value)
    {
        if (value.Length == 1)
            return !char.IsLetterOrDigit(value[0]);

        return value.All(c => !char.IsLetterOrDigit(c) && !char.IsWhiteSpace(c));
    }
}
