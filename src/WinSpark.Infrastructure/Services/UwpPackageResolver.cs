using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Extensions.Logging;
using WinSpark.Domain.Interfaces.Services;

namespace WinSpark.Infrastructure.Services;

public sealed class UwpPackageResolver : IUwpPackageResolver
{
    private const uint ProcessQueryLimitedInformation = 0x1000;

    private static readonly HashSet<string> UwpHostProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "applicationframehost",
        "winstore.app",
        "systemsettings",
        "calculatorapp",
        "photos",
        "clock",
        "microsoft.photos",
        "windowsinternal.composableshell.experiences.textinput.inputapp"
    };

    private static readonly HashSet<string> IgnoredTitles = new(StringComparer.OrdinalIgnoreCase)
    {
        "",
        "PopupHost",
        "Program Manager",
        "Windows Input Experience",
        "Microsoft Text Input Application"
    };

    private static readonly Dictionary<string, string> KnownPackageTitles = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Calculator"] = "Calculator",
        ["Settings"] = "Settings",
        ["Photos"] = "Photos",
        ["Clock"] = "Clock",
        ["Alarms & Clock"] = "Clock",
        ["Snipping Tool"] = "Snipping Tool",
        ["Paint"] = "Paint",
        ["Media Player"] = "Media Player",
        ["Camera"] = "Camera",
        ["Maps"] = "Maps",
        ["Mail"] = "Mail",
        ["Calendar"] = "Calendar",
        ["Store"] = "Microsoft Store",
        ["Microsoft Store"] = "Microsoft Store",
        ["WhatsApp"] = "WhatsApp"
    };

    private readonly ILogger<UwpPackageResolver> _logger;

    public UwpPackageResolver(ILogger<UwpPackageResolver> logger) => _logger = logger;

    public bool IsUwpHostProcess(string processName)
    {
        if (string.IsNullOrWhiteSpace(processName))
            return false;

        var baseName = NormalizeProcessName(processName);
        return UwpHostProcesses.Contains(baseName);
    }

    public string? ResolveDisplayName(string processName, string? windowTitle, int processId = 0)
    {
        if (!IsUwpHostProcess(processName) && !IsLikelyPackagedApp(processName))
            return null;

        var fromTitle = ResolveFromWindowTitle(windowTitle);
        if (fromTitle is not null)
            return fromTitle;

        if (processId > 0)
        {
            var fromPackage = TryResolveFromPackage(processId);
            if (fromPackage is not null)
                return fromPackage;
        }

        return null;
    }

    private static bool IsLikelyPackagedApp(string processName)
    {
        var baseName = NormalizeProcessName(processName);
        return baseName is "calculatorapp" or "photos" or "clock" or "systemsettings";
    }

    private static string? ResolveFromWindowTitle(string? windowTitle)
    {
        if (string.IsNullOrWhiteSpace(windowTitle) || IgnoredTitles.Contains(windowTitle.Trim()))
            return null;

        var title = windowTitle.Trim();

        if (KnownPackageTitles.TryGetValue(title, out var known))
            return known;

        var dashIndex = title.IndexOf(" - ", StringComparison.Ordinal);
        if (dashIndex > 0)
        {
            var prefix = title[..dashIndex].Trim();
            if (!string.IsNullOrEmpty(prefix) && !IgnoredTitles.Contains(prefix))
            {
                if (KnownPackageTitles.TryGetValue(prefix, out var prefixKnown))
                    return prefixKnown;
                return prefix;
            }
        }

        if (title.Length is > 0 and <= 48 && !title.Contains('\\') && !title.Contains(':'))
            return title;

        return null;
    }

    private string? TryResolveFromPackage(int processId)
    {
        try
        {
            var handle = OpenProcess(ProcessQueryLimitedInformation, false, processId);
            if (handle == IntPtr.Zero)
                return null;

            try
            {
                uint length = 0;
                _ = GetPackageFullName(handle, ref length, null);
                if (length == 0)
                    return null;

                var buffer = new StringBuilder((int)length);
                if (GetPackageFullName(handle, ref length, buffer) != 0)
                    return null;

                return MapPackageToDisplayName(buffer.ToString());
            }
            finally
            {
                CloseHandle(handle);
            }
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Failed to resolve UWP package for PID {ProcessId}", processId);
            return null;
        }
    }

    private static string? MapPackageToDisplayName(string packageFullName)
    {
        if (string.IsNullOrWhiteSpace(packageFullName))
            return null;

        var familyName = packageFullName.Split('_')[0];

        return familyName.ToLowerInvariant() switch
        {
            var n when n.Contains("calculator") => "Calculator",
            var n when n.Contains("photos") => "Photos",
            var n when n.Contains("clock") || n.Contains("alarms") => "Clock",
            var n when n.Contains("settings") || n.Contains("windows.immersivecontrolpanel") => "Settings",
            var n when n.Contains("paint") => "Paint",
            var n when n.Contains("store") => "Microsoft Store",
            var n when n.Contains("camera") => "Camera",
            var n when n.Contains("maps") => "Maps",
            var n when n.Contains("mail") => "Mail",
            var n when n.Contains("calendar") => "Calendar",
            var n when n.Contains("whatsapp") => "WhatsApp",
            _ => FormatPackageFamilyName(familyName)
        };
    }

    private static string FormatPackageFamilyName(string familyName)
    {
        var lastSegment = familyName.Split('.').LastOrDefault() ?? familyName;
        if (string.IsNullOrWhiteSpace(lastSegment))
            return familyName;

        return char.ToUpperInvariant(lastSegment[0]) + lastSegment[1..];
    }

    private static string NormalizeProcessName(string processName)
    {
        var baseName = processName;
        if (baseName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            baseName = baseName[..^4];
        return baseName;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint dwDesiredAccess, bool bInheritHandle, int dwProcessId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr hObject);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int GetPackageFullName(IntPtr hProcess, ref uint packageFullNameLength, StringBuilder? packageFullName);
}
