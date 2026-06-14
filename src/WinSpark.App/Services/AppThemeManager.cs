using System.Windows;

namespace WinSpark.App.Services;

public static class AppThemeManager
{
    public const string LightThemeId = "light";
    public const string DarkThemeId = "dark";

    public static void Apply(string themeId)
    {
        var dictionary = new ResourceDictionary
        {
            Source = new Uri(
                themeId.Equals(DarkThemeId, StringComparison.OrdinalIgnoreCase)
                    ? "Themes/DarkTheme.xaml"
                    : "Themes/LightTheme.xaml",
                UriKind.Relative)
        };

        var merged = Application.Current.Resources.MergedDictionaries;
        for (var i = 0; i < merged.Count; i++)
        {
            var source = merged[i].Source?.OriginalString ?? string.Empty;
            if (source.Contains("LightTheme.xaml", StringComparison.OrdinalIgnoreCase) ||
                source.Contains("DarkTheme.xaml", StringComparison.OrdinalIgnoreCase))
            {
                merged[i] = dictionary;
                return;
            }
        }

        merged.Add(dictionary);
    }

    public static string ToThemeId(string displayName) =>
        displayName.Equals("Dark", StringComparison.OrdinalIgnoreCase) ? DarkThemeId : LightThemeId;

    public static string ToDisplayName(string? themeId) =>
        themeId?.Equals(DarkThemeId, StringComparison.OrdinalIgnoreCase) == true ? "Dark" : "Light";
}
