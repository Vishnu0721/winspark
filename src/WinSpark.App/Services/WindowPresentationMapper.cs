using System.IO;
using System.Windows.Media;
using WinSpark.App.ViewModels;
using WinSpark.Domain.Interfaces.Services;
using WinSpark.Domain.Models;
using WinSpark.Domain.Utilities;
using WinSpark.Infrastructure.Services;

namespace WinSpark.App.Services;

public sealed class WindowPresentationMapper
{
    private readonly ApplicationIconService _iconService;
    private readonly IWindowTitleFormatter _titleFormatter;

    public WindowPresentationMapper(ApplicationIconService iconService, IWindowTitleFormatter titleFormatter)
    {
        _iconService = iconService;
        _titleFormatter = titleFormatter;
    }

    public WindowItemViewModel ToViewModel(WindowInfo window)
    {
        var icon = ResolveIcon(window.ExecutablePath, window.ProcessName);
        var displayTitle = _titleFormatter.FormatDisplayTitle(window.Title, window.FriendlyName);
        var displayLabel = _titleFormatter.FormatWindowListLabel(window.FriendlyName, window.Title);
        return new WindowItemViewModel(window, icon, displayLabel, displayTitle);
    }

    public ApplicationGroupViewModel ToGroupViewModel(string friendlyName, string processName, IReadOnlyList<WindowInfo> windows)
    {
        var first = windows.FirstOrDefault();
        var icon = ResolveIcon(first?.ExecutablePath, first?.ProcessName ?? processName);
        var items = windows.Select(ToViewModel).OrderBy(w => w.DisplayLabel).ToList();
        return new ApplicationGroupViewModel(friendlyName, processName, icon, items);
    }

    private ImageSource? ResolveIcon(string? executablePath, string? processName)
    {
        var icon = _iconService.GetIconForExecutable(executablePath);
        if (icon is not null)
            return icon;

        if (!IsWhatsAppRelatedProcess(processName))
            return null;

        var standalone = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "WhatsApp",
            "WhatsApp.exe");
        return _iconService.GetIconForExecutable(standalone);
    }

    private static bool IsWhatsAppRelatedProcess(string? processName) =>
        WhatsAppProcessHelper.IsDesktopProcessName(processName) ||
        WhatsAppWindowTitles.IsWebViewHostProcess(processName);
}
