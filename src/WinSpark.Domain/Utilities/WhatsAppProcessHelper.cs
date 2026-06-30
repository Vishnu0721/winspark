namespace WinSpark.Domain.Utilities;

/// <summary>
/// Process names used by WhatsApp Desktop (standalone and Microsoft Store builds).
/// </summary>
public static class WhatsAppProcessHelper
{
    public static readonly string[] DesktopProcessNames = ["WhatsApp", "WhatsApp.Root"];

    public static bool IsDesktopProcessName(string? processName)
    {
        if (string.IsNullOrWhiteSpace(processName))
            return false;

        var baseName = processName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            ? processName[..^4]
            : processName;

        return DesktopProcessNames.Any(n =>
            baseName.Equals(n, StringComparison.OrdinalIgnoreCase));
    }
}
