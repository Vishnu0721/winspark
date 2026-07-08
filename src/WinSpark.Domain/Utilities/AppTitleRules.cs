using System.Text.RegularExpressions;
using WinSpark.Domain.Enums;

namespace WinSpark.Domain.Utilities;

public static class AppTitleRules
{
    public static (string Headline, string Primary, string Secondary, string Summary) Parse(
        AppObservationKind kind,
        string windowTitle)
    {
        var title = string.IsNullOrWhiteSpace(windowTitle) ? string.Empty : windowTitle.Trim();

        return kind switch
        {
            AppObservationKind.Outlook => ParseOutlook(title),
            AppObservationKind.Explorer => ParseExplorer(title),
            AppObservationKind.Wps => ParseWps(title),
            AppObservationKind.Cursor => ParseEditor(title, AppObservationKind.Cursor),
            AppObservationKind.VsCode => ParseEditor(title, AppObservationKind.VsCode),
            AppObservationKind.Notepad => ParseNotepad(title),
            _ => (title, title, "—", "Application context from window title.")
        };
    }

    public static string BuildSummary(AppObservationKind kind, string headline, string secondary)
    {
        var app = AppObservationRules.ResolveDisplayName(kind);
        if (string.IsNullOrWhiteSpace(secondary) || secondary == "—")
            return $"{app}: {headline}";

        return $"{app}: {headline} — {secondary}";
    }

    private static (string Headline, string Primary, string Secondary, string Summary) ParseOutlook(string title)
    {
        var idx = title.IndexOf(" - Outlook", StringComparison.OrdinalIgnoreCase);
        var subject = idx > 0 ? title[..idx].Trim() : title;
        var headline = string.IsNullOrWhiteSpace(subject) ? "Outlook" : subject;
        var summary = BuildSummary(AppObservationKind.Outlook, headline, "Mail");
        return (headline, headline, "Mail", summary);
    }

    private static (string Headline, string Primary, string Secondary, string Summary) ParseExplorer(string title)
    {
        var folder = ExtractFolderPath(title);
        var headline = string.IsNullOrWhiteSpace(folder) ? title : folder;
        var summary = BuildSummary(AppObservationKind.Explorer, headline, title);
        return (headline, headline, title, summary);
    }

    private static (string Headline, string Primary, string Secondary, string Summary) ParseEditor(
        string title,
        AppObservationKind kind)
    {
        var editorSuffix = kind == AppObservationKind.VsCode ? "Visual Studio Code" : "Cursor";
        var suffix = $" - {editorSuffix}";
        string file;
        string workspace;

        if (title.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
        {
            var body = title[..^suffix.Length].Trim();
            var parts = body.Split([" - "], StringSplitOptions.RemoveEmptyEntries);
            file = parts.Length > 0 ? parts[0].Trim() : body;
            workspace = parts.Length > 1 ? parts[^1].Trim() : "—";
        }
        else
        {
            file = title;
            workspace = "—";
        }

        var headline = string.IsNullOrWhiteSpace(file) ? title : file;
        var appName = AppObservationRules.ResolveDisplayName(kind);
        var summary = workspace == "—"
            ? BuildSummary(kind, headline, appName)
            : $"{appName}: {headline} in {workspace}";

        return (headline, headline, workspace, summary);
    }

    private static (string Headline, string Primary, string Secondary, string Summary) ParseNotepad(string title)
    {
        var suffixes = new[] { " - Notepad", " - Notepad++" };
        var file = title;
        foreach (var suffix in suffixes)
        {
            var idx = title.IndexOf(suffix, StringComparison.OrdinalIgnoreCase);
            if (idx > 0)
            {
                file = title[..idx].Trim();
                break;
            }
        }

        var headline = string.IsNullOrWhiteSpace(file) ? title : file;
        return (headline, headline, "Text document", BuildSummary(AppObservationKind.Notepad, headline, "Text document"));
    }

    private static (string Headline, string Primary, string Secondary, string Summary) ParseWps(string title)
    {
        var idx = title.IndexOf(" - WPS Office", StringComparison.OrdinalIgnoreCase);
        var fileOrSheet = idx > 0 ? title[..idx].Trim() : title;
        var headline = string.IsNullOrWhiteSpace(fileOrSheet) ? "WPS Office" : fileOrSheet;
        var summary = BuildSummary(AppObservationKind.Wps, headline, "Document");
        return (headline, headline, "Document", summary);
    }

    internal static string ExtractFolderPath(string title)
    {
        if (string.IsNullOrWhiteSpace(title))
            return string.Empty;

        var match = Regex.Match(title, @"^[A-Z]:\\.+|^\\\\.+");
        if (match.Success)
            return match.Value.Trim();

        var parts = title.Split([" - "], StringSplitOptions.RemoveEmptyEntries);
        return parts.Length > 0 ? parts[0].Trim() : title;
    }
}
