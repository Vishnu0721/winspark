using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;
using WinSpark.Domain.Interfaces.Engines;
using WinSpark.Domain.Models;
using WinSpark.Domain.Utilities;

namespace WinSpark.AI.Agents.Communication;

internal sealed class WhatsAppDetectionResult
{
    public bool IsInstalled { get; init; }
    public bool IsRunning { get; init; }
    public string InstallSource { get; init; } = string.Empty;
    public string? ExecutablePath { get; init; }
    public IReadOnlyList<ProcessInfo> Processes { get; init; } = [];
    public WindowInfo? MainWindow { get; init; }
    public bool HasConversationList { get; init; }
    public bool HasChatWindow { get; init; }
    public bool HasMessageInput { get; init; }
    public bool HasSendButton { get; init; }
    public IReadOnlyDictionary<string, object> DetectionPaths { get; init; } = new Dictionary<string, object>();

    public sealed class ProcessInfo
    {
        public int Id { get; init; }
        public string Name { get; init; } = string.Empty;
        public string? PackageName { get; init; }
    }
}

internal static class WhatsAppDetector
{
    private const uint ProcessQueryLimitedInformation = 0x1000;

    public static async Task<WhatsAppDetectionResult> DetectAsync(
        IWindowDiscoveryEngine? discoveryEngine = null,
        IWindowIntelligenceEngine? intelligenceEngine = null,
        CancellationToken cancellationToken = default)
    {
        var paths = new Dictionary<string, object>();

        var processResult = DetectViaProcesses();
        paths["process_enumeration"] = new
        {
            pass = processResult.Found,
            processes = processResult.RunningProcesses.Select(p => new { p.Id, p.Name, p.PackageName }).ToList()
        };

        var registryResult = DetectViaRegistry();
        paths["registry"] = new { pass = registryResult.Found, source = registryResult.Source };

        var packageResult = DetectViaPackageApi(processResult.RunningProcesses);
        paths["installed_package_api"] = new { pass = packageResult.Found, source = packageResult.Source };

        var standalonePath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WhatsApp", "WhatsApp.exe");
        var standaloneExists = File.Exists(standalonePath);
        paths["standalone_path"] = new { path = standalonePath, exists = standaloneExists };

        WindowInfo? mainWindow = null;
        if (discoveryEngine is not null)
        {
            await discoveryEngine.DiscoverAsync(cancellationToken).ConfigureAwait(false);
            var snapshot = discoveryEngine.CurrentSnapshot;
            var windows = snapshot?.Windows ?? [];
            mainWindow = windows
                .Where(w => IsWhatsAppWindow(w))
                .OrderByDescending(w => WhatsAppWindowTitles.ScoreObservationWindow(w.ProcessName, w.Title))
                .ThenByDescending(w => w.IsActive)
                .FirstOrDefault()
                ?? windows.FirstOrDefault(w => w.Title.Contains("WhatsApp", StringComparison.OrdinalIgnoreCase));

            paths["window_discovery"] = new
            {
                pass = mainWindow is not null,
                windowCount = windows.Count(w => IsWhatsAppWindow(w) || w.Title.Contains("WhatsApp", StringComparison.OrdinalIgnoreCase)),
                titles = windows.Where(w => IsWhatsAppWindow(w) || w.Title.Contains("WhatsApp", StringComparison.OrdinalIgnoreCase))
                    .Select(w => new { w.Title, w.ProcessName, w.ProcessId }).ToList()
            };
        }

        var isInstalled = standaloneExists || registryResult.Found || packageResult.Found || processResult.Found;
        var isRunning = processResult.RunningProcesses.Count > 0 || mainWindow is not null;

        var installSource = standaloneExists ? "standalone"
            : packageResult.Found ? packageResult.Source
            : registryResult.Found ? registryResult.Source
            : processResult.Found ? $"process:{processResult.RunningProcesses[0].Name}"
            : string.Empty;

        bool hasConversationList = false, hasChatWindow = false, hasMessageInput = false, hasSendButton = false;

        if (mainWindow is not null && intelligenceEngine is not null)
        {
            try
            {
                var analysis = await intelligenceEngine.AnalyzeWindowAsync(mainWindow, cancellationToken).ConfigureAwait(false);
                if (analysis.IsSuccess && analysis.RootControl is not null)
                {
                    var types = CollectControlInfo(analysis.RootControl);
                    hasConversationList = types.Any(t => t.Contains("List", StringComparison.OrdinalIgnoreCase) ||
                                                         t.Contains("Tree", StringComparison.OrdinalIgnoreCase));
                    hasChatWindow = types.Any(t => t.Contains("Pane", StringComparison.OrdinalIgnoreCase) ||
                                                   t.Contains("Document", StringComparison.OrdinalIgnoreCase));
                    hasMessageInput = types.Any(t => t.Contains("Edit", StringComparison.OrdinalIgnoreCase) ||
                                                     t.Contains("Text", StringComparison.OrdinalIgnoreCase));
                    hasSendButton = types.Any(t => t.Contains("Button", StringComparison.OrdinalIgnoreCase));

                    paths["ui_automation"] = new
                    {
                        pass = analysis.IsSuccess,
                        controlCount = types.Count,
                        controlTypes = types.Distinct().Take(15).ToList(),
                        hasConversationList,
                        hasChatWindow,
                        hasMessageInput,
                        hasSendButton
                    };
                }
            }
            catch (Exception ex)
            {
                paths["ui_automation"] = new { pass = false, error = ex.Message };
            }
        }

        return new WhatsAppDetectionResult
        {
            IsInstalled = isInstalled,
            IsRunning = isRunning,
            InstallSource = installSource,
            ExecutablePath = standaloneExists ? standalonePath : null,
            Processes = processResult.RunningProcesses,
            MainWindow = mainWindow,
            HasConversationList = hasConversationList,
            HasChatWindow = hasChatWindow,
            HasMessageInput = hasMessageInput,
            HasSendButton = hasSendButton,
            DetectionPaths = paths
        };
    }

    public static bool IsWhatsAppProcess(string processName)
    {
        var normalized = NormalizeProcessName(processName);
        return normalized is "whatsapp" or "whatsapp.root" or "applicationframehost"
            || normalized.StartsWith("whatsapp", StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsWhatsAppWindow(WindowInfo window) =>
        WhatsAppWindowTitles.IsObservationTarget(window.ProcessName, window.Title);

    private static (List<WhatsAppDetectionResult.ProcessInfo> RunningProcesses, bool Found) DetectViaProcesses()
    {
        var found = new List<WhatsAppDetectionResult.ProcessInfo>();
        foreach (var proc in Process.GetProcesses())
        {
            try
            {
                if (!IsWhatsAppProcess(proc.ProcessName))
                    continue;

                var package = TryGetPackageName(proc.Id);
                if (proc.ProcessName.Equals("ApplicationFrameHost", StringComparison.OrdinalIgnoreCase) &&
                    package is not null && !package.Contains("whatsapp", StringComparison.OrdinalIgnoreCase))
                    continue;

                found.Add(new WhatsAppDetectionResult.ProcessInfo
                {
                    Id = proc.Id,
                    Name = proc.ProcessName,
                    PackageName = package
                });
            }
            catch { /* access denied */ }
        }

        return (found, found.Count > 0);
    }

    private static (bool Found, string Source) DetectViaRegistry()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\WhatsApp");
            if (key is not null)
                return (true, "registry:HKCU\\Software\\WhatsApp");
        }
        catch { /* ignore */ }

        foreach (var root in new[] { Registry.CurrentUser, Registry.LocalMachine })
        {
            try
            {
                using var uninstall = root.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall");
                if (uninstall is null) continue;

                foreach (var subName in uninstall.GetSubKeyNames())
                {
                    using var sub = uninstall.OpenSubKey(subName);
                    var displayName = sub?.GetValue("DisplayName") as string;
                    if (displayName?.Contains("WhatsApp", StringComparison.OrdinalIgnoreCase) == true)
                        return (true, $"registry:uninstall:{displayName}");
                }
            }
            catch { /* ignore */ }
        }

        try
        {
            using var appPaths = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\WhatsApp.exe");
            if (appPaths?.GetValue(null) is string path && File.Exists(path))
                return (true, "registry:AppPaths");
        }
        catch { /* ignore */ }

        return (false, string.Empty);
    }

    private static (bool Found, string Source) DetectViaPackageApi(IReadOnlyList<WhatsAppDetectionResult.ProcessInfo> processes)
    {
        foreach (var proc in processes)
        {
            if (proc.PackageName?.Contains("whatsapp", StringComparison.OrdinalIgnoreCase) == true)
                return (true, $"package:{proc.PackageName}");
        }

        foreach (var proc in Process.GetProcessesByName("WhatsApp"))
        {
            var package = TryGetPackageName(proc.Id);
            if (package?.Contains("whatsapp", StringComparison.OrdinalIgnoreCase) == true)
                return (true, $"package:{package}");
        }

        return (false, string.Empty);
    }

    private static string? TryGetPackageName(int processId)
    {
        try
        {
            var handle = OpenProcess(ProcessQueryLimitedInformation, false, processId);
            if (handle == IntPtr.Zero) return null;

            try
            {
                uint length = 0;
                _ = GetPackageFullName(handle, ref length, null);
                if (length == 0) return null;

                var buffer = new StringBuilder((int)length);
                return GetPackageFullName(handle, ref length, buffer) == 0 ? buffer.ToString() : null;
            }
            finally
            {
                CloseHandle(handle);
            }
        }
        catch
        {
            return null;
        }
    }

    private static List<string> CollectControlInfo(UiControlInfo node)
    {
        var result = new List<string> { node.ControlType.ToString() };
        if (!string.IsNullOrEmpty(node.Name))
            result.Add(node.Name);
        foreach (var child in node.Children)
            result.AddRange(CollectControlInfo(child));
        return result;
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
