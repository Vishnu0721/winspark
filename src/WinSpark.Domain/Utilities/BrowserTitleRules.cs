using System.Text.RegularExpressions;

namespace WinSpark.Domain.Utilities;

public static class BrowserTitleRules
{
    private static readonly string[] TitleSuffixes =
    [
        " - Google Chrome",
        " - Microsoft Edge",
        " - Mozilla Firefox",
        " - Profile 1",
        " - Profile 2",
        " - Profile 3"
    ];

    private static readonly HashSet<string> SensitiveKeywords = new(StringComparer.OrdinalIgnoreCase)
    {
        "bank", "paypal", "chase", "wellsfargo", "login", "signin", "sign in", "auth"
    };

    private static readonly Dictionary<string, string> KnownPageDomains = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Example Domain"] = "example.com",
        ["Example"] = "example.com",
        ["Google"] = "google.com",
        ["Gmail"] = "mail.google.com",
        ["YouTube"] = "youtube.com",
        ["GitHub"] = "github.com",
        ["Microsoft"] = "microsoft.com"
    };

    public static (string PageTitle, string Domain, string BrowserName) ParseTitle(string? title, string? processName)
    {
        var browserName = BrowserProcessRules.ResolveBrowserDisplayName(processName);
        if (string.IsNullOrWhiteSpace(title))
            return ("Unknown page", string.Empty, browserName);

        var cleaned = StripBrowserSuffix(title);
        var urlFromTitle = TryExtractUrl(cleaned);
        if (!string.IsNullOrWhiteSpace(urlFromTitle))
        {
            var host = ExtractHost(urlFromTitle) ?? urlFromTitle;
            return (cleaned, host, browserName);
        }

        var page = ExtractPageTitle(cleaned);
        var domain = ExtractDomainFromTitle(cleaned, page);
        return (page, domain, browserName);
    }

    public static string ExtractPageTitle(string? title)
    {
        if (string.IsNullOrWhiteSpace(title))
            return string.Empty;

        var cleaned = StripBrowserSuffix(title);
        var parts = cleaned.Split([" - ", " | ", " — "], StringSplitOptions.RemoveEmptyEntries);
        return parts.Length > 0 ? parts[0].Trim() : cleaned.Trim();
    }

    public static string ExtractDomainFromTitle(string? title, string? pageTitle = null)
    {
        if (string.IsNullOrWhiteSpace(title))
            return string.Empty;

        var cleaned = StripBrowserSuffix(title);
        var url = TryExtractUrl(cleaned);
        if (!string.IsNullOrWhiteSpace(url))
            return ExtractHost(url) ?? string.Empty;

        var match = Regex.Match(cleaned, @"([a-zA-Z0-9][-a-zA-Z0-9]*\.[a-zA-Z]{2,})");
        if (match.Success)
            return match.Groups[1].Value;

        var page = pageTitle ?? ExtractPageTitle(cleaned);
        if (!string.IsNullOrEmpty(page) && KnownPageDomains.TryGetValue(page, out var known))
            return known;

        return string.Empty;
    }

    public static string? ExtractHost(string? urlOrHost)
    {
        if (string.IsNullOrWhiteSpace(urlOrHost))
            return null;

        var trimmed = urlOrHost.Trim();
        if (trimmed.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                return new Uri(trimmed).Host;
            }
            catch
            {
                return null;
            }
        }

        if (LooksLikeHost(trimmed))
            return trimmed;

        return null;
    }

    public static bool LooksLikeBrowserWindowTitle(string? title) =>
        TryInferProcessName(title, out _);

    public static bool TryInferProcessName(string? title, out string processName)
    {
        processName = string.Empty;
        if (string.IsNullOrWhiteSpace(title))
            return false;

        var trimmed = title.Trim();
        if (trimmed.Contains("- Google Chrome", StringComparison.OrdinalIgnoreCase))
        {
            processName = "chrome.exe";
            return true;
        }

        if (trimmed.Contains("- Microsoft Edge", StringComparison.OrdinalIgnoreCase))
        {
            processName = "msedge.exe";
            return true;
        }

        if (trimmed.Contains("- Mozilla Firefox", StringComparison.OrdinalIgnoreCase))
        {
            processName = "firefox.exe";
            return true;
        }

        return false;
    }

    public static bool LooksLikeUrl(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return false;

        var trimmed = value.Trim();
        if (trimmed.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            return true;

        return LooksLikeHost(trimmed);
    }

    public static bool IsSensitiveDomain(string? domainOrUrl)
    {
        if (string.IsNullOrWhiteSpace(domainOrUrl))
            return false;

        return SensitiveKeywords.Any(keyword =>
            domainOrUrl.Contains(keyword, StringComparison.OrdinalIgnoreCase));
    }

    public static string BuildSummary(string browserName, string pageTitle, string domainOrUrl, string urlSource)
    {
        var page = string.IsNullOrWhiteSpace(pageTitle) ? "Unknown page" : pageTitle;
        var location = string.IsNullOrWhiteSpace(domainOrUrl) ? "URL unavailable" : domainOrUrl;
        var source = urlSource.Equals("uia", StringComparison.OrdinalIgnoreCase) ? "address bar" : "window title";
        return $"{browserName}: {page} — {location} ({source})";
    }

    private static string StripBrowserSuffix(string title)
    {
        var cleaned = title.Trim();
        foreach (var suffix in TitleSuffixes)
        {
            var idx = cleaned.LastIndexOf(suffix, StringComparison.OrdinalIgnoreCase);
            if (idx > 0)
                cleaned = cleaned[..idx].Trim();
        }

        return cleaned;
    }

    private static string? TryExtractUrl(string text)
    {
        var urlMatch = Regex.Match(text, @"(https?://[^\s]+)", RegexOptions.IgnoreCase);
        return urlMatch.Success ? urlMatch.Groups[1].Value : null;
    }

    private static bool LooksLikeHost(string value)
    {
        if (value.Contains(' ') || value.Length > 253)
            return false;

        return Regex.IsMatch(value, @"^[a-zA-Z0-9][-a-zA-Z0-9.]*\.[a-zA-Z]{2,}$");
    }
}
