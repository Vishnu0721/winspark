using System.Windows.Media;
using WinSpark.Domain.Models;
using WinSpark.Infrastructure.Services;
using WinSpark.App.ViewModels;

namespace WinSpark.App.Services;

public sealed class WindowPresentationMapper
{
    private readonly ApplicationIconService _iconService;

    public WindowPresentationMapper(ApplicationIconService iconService)
    {
        _iconService = iconService;
    }

    public WindowItemViewModel ToViewModel(WindowInfo window)
    {
        var icon = ResolveIcon(window.ExecutablePath);
        return new WindowItemViewModel(window, icon);
    }

    public ApplicationGroupViewModel ToGroupViewModel(string friendlyName, string processName, IReadOnlyList<WindowInfo> windows)
    {
        var icon = ResolveIcon(windows.FirstOrDefault()?.ExecutablePath);
        var items = windows.Select(ToViewModel).OrderBy(w => w.Title).ToList();
        return new ApplicationGroupViewModel(friendlyName, processName, icon, items);
    }

    private ImageSource? ResolveIcon(string? executablePath) =>
        _iconService.GetIconForExecutable(executablePath);
}
