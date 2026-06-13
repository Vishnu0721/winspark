using System.IO;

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

        var icon = ResolveIcon(window.ExecutablePath, window.ProcessName);

        return new WindowItemViewModel(window, icon);

    }



    public ApplicationGroupViewModel ToGroupViewModel(string friendlyName, string processName, IReadOnlyList<WindowInfo> windows)

    {

        var first = windows.FirstOrDefault();

        var icon = ResolveIcon(first?.ExecutablePath, first?.ProcessName ?? processName);

        var items = windows.Select(ToViewModel).OrderBy(w => w.Title).ToList();

        return new ApplicationGroupViewModel(friendlyName, processName, icon, items);

    }



    private ImageSource? ResolveIcon(string? executablePath, string? processName)

    {

        var icon = _iconService.GetIconForExecutable(executablePath);

        if (icon is not null)

            return icon;



        if (!IsWhatsAppProcess(processName))

            return null;



        var standalone = Path.Combine(

            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),

            "WhatsApp",

            "WhatsApp.exe");

        return _iconService.GetIconForExecutable(standalone);

    }



    private static bool IsWhatsAppProcess(string? processName) =>

        !string.IsNullOrWhiteSpace(processName) &&

        processName.Contains("whatsapp", StringComparison.OrdinalIgnoreCase);

}

