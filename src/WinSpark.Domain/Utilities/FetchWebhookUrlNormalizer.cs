using WinSpark.Domain.Models.Connectors;

namespace WinSpark.Domain.Utilities;

/// <summary>Fixes common mistakes when pasting Fetch-Webhook poll URLs.</summary>
public static class FetchWebhookUrlNormalizer
{
    public static string NormalizePollUrl(string? raw, string groupName)
    {
        if (string.IsNullOrWhiteSpace(groupName))
            groupName = "group";

        if (string.IsNullOrWhiteSpace(raw))
            return FetchWebhookDefaults.MockUrlForGroup(groupName);

        var slug = Uri.EscapeDataString(groupName.Trim());
        var s = raw.Trim();

        if (s.StartsWith("POST ", StringComparison.OrdinalIgnoreCase))
            s = s[5..].TrimStart();
        if (s.StartsWith("GET ", StringComparison.OrdinalIgnoreCase))
            s = s[4..].TrimStart();

        if (s.Contains("/api/inject/", StringComparison.OrdinalIgnoreCase) ||
            s.Contains("/api/inject-batch/", StringComparison.OrdinalIgnoreCase))
            return FetchWebhookDefaults.MockUrlForGroup(groupName);

        var httpIdx = s.IndexOf("http://", StringComparison.OrdinalIgnoreCase);
        var httpsIdx = s.IndexOf("https://", StringComparison.OrdinalIgnoreCase);
        var start = httpIdx >= 0 ? httpIdx : httpsIdx;
        if (start > 0)
            s = s[start..];

        var space = s.IndexOf(' ');
        if (space > 0)
            s = s[..space];

        s = s
            .Replace("{group}", slug, StringComparison.OrdinalIgnoreCase)
            .Replace("{groupname}", slug, StringComparison.OrdinalIgnoreCase)
            .Replace("group-name", slug, StringComparison.OrdinalIgnoreCase);

        if (IsLocalMockWebhookUrl(s))
            return FetchWebhookDefaults.MockUrlForGroup(groupName);

        return s.Trim();
    }

    private static bool IsLocalMockWebhookUrl(string url)
    {
        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri))
            return false;

        if (!uri.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase) &&
            !uri.Host.Equals("127.0.0.1", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return uri.AbsolutePath.Contains("/webhook/", StringComparison.OrdinalIgnoreCase);
    }

    public static bool TryValidatePollUrl(string url, out string error)
    {
        error = string.Empty;
        if (string.IsNullOrWhiteSpace(url))
        {
            error = "Poll URL is empty.";
            return false;
        }

        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            error = "Poll URL must start with http:// or https:// (not POST …). Example: http://localhost:5001/webhook/Infosys";
            return false;
        }

        if (uri.Scheme is not "http" and not "https")
        {
            error = "Poll URL must use http or https.";
            return false;
        }

        if (url.Contains("/api/inject", StringComparison.OrdinalIgnoreCase))
        {
            error = "That is the inject URL (POST only). Poll URL example: http://localhost:5001/webhook/YourGroup";
            return false;
        }

        return true;
    }
}
