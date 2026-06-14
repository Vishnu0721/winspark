using WinSpark.Domain.Interfaces.Services;

namespace WinSpark.Infrastructure.Services;

public sealed class WindowTitleFormatter : IWindowTitleFormatter
{
    public string FormatDisplayTitle(string? windowTitle, string friendlyAppName)
    {
        if (string.IsNullOrWhiteSpace(windowTitle))
            return friendlyAppName;

        var trimmed = windowTitle.Trim();
        if (trimmed.Equals(friendlyAppName, StringComparison.OrdinalIgnoreCase))
            return friendlyAppName;

        if (trimmed.Equals("WhatsApp", StringComparison.OrdinalIgnoreCase))
            return "Chat list";

        var whatsAppSuffix = trimmed.LastIndexOf("- WhatsApp", StringComparison.OrdinalIgnoreCase);
        if (whatsAppSuffix > 0)
            return trimmed[..whatsAppSuffix].Trim();

        if (trimmed.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            return trimmed[..^4];

        return trimmed;
    }

    public string FormatWindowListLabel(string friendlyAppName, string? windowTitle)
    {
        var title = FormatDisplayTitle(windowTitle, friendlyAppName);
        if (title.Equals(friendlyAppName, StringComparison.OrdinalIgnoreCase))
            return friendlyAppName;

        return $"{friendlyAppName} · {title}";
    }
}
