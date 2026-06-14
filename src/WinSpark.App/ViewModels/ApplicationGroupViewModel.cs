using System.Collections.ObjectModel;

using System.Windows.Media;

using CommunityToolkit.Mvvm.ComponentModel;

using WinSpark.Domain.Models;



namespace WinSpark.App.ViewModels;



public partial class ApplicationGroupViewModel : ObservableObject

{

    public string ProcessName { get; }



    [ObservableProperty] private string _friendlyName;

    [ObservableProperty] private ImageSource? _icon;



    public ObservableCollection<WindowItemViewModel> Windows { get; } = [];



    public int WindowCount => Windows.Count;

    public string WindowCountDisplay => WindowCount == 1 ? "1 window" : $"{WindowCount} windows";

    public bool HasActiveWindow => Windows.Any(w => w.IsActive);



    public ApplicationGroupViewModel(string friendlyName, string processName, ImageSource? icon, IEnumerable<WindowItemViewModel> windows)

    {

        _friendlyName = friendlyName;

        ProcessName = processName;

        _icon = icon;

        foreach (var w in windows)

            Windows.Add(w);

    }



    public void UpdatePresentation(string friendlyName, ImageSource? icon)

    {

        if (!string.Equals(FriendlyName, friendlyName, StringComparison.Ordinal))

            FriendlyName = friendlyName;



        if (!ReferenceEquals(Icon, icon))

            Icon = icon;

    }



    public void SyncWindows(IReadOnlyList<WindowItemViewModel> incoming)

    {

        var byHandle = incoming.ToDictionary(w => w.Handle);

        for (var i = Windows.Count - 1; i >= 0; i--)

        {

            if (!byHandle.ContainsKey(Windows[i].Handle))

                Windows.RemoveAt(i);

        }



        foreach (var src in incoming)

        {

            var existing = Windows.FirstOrDefault(w => w.Handle == src.Handle);

            if (existing is not null)

                existing.UpdateFrom(new WindowInfo

                {

                    Handle = src.Handle,

                    Title = src.Title,

                    ProcessName = src.ProcessName,

                    FriendlyName = src.FriendlyName,

                    ProcessId = src.ProcessId,

                    ExecutablePath = src.ExecutablePath,

                    MemoryBytes = src.MemoryBytes,

                    CpuPercent = src.CpuPercent,

                    StartTimeUtc = src.StartTimeUtc,

                    WindowState = src.WindowState,

                    IsActive = src.IsActive

                }, src.DisplayLabel, src.DisplayTitle);

            else

                Windows.Add(src);

        }



        OnPropertyChanged(nameof(WindowCount));

        OnPropertyChanged(nameof(WindowCountDisplay));

        OnPropertyChanged(nameof(HasActiveWindow));

    }



    public void NotifyActiveStateChanged()

    {

        OnPropertyChanged(nameof(HasActiveWindow));

    }

}

