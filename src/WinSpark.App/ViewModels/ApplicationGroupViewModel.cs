using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;

namespace WinSpark.App.ViewModels;

public partial class ApplicationGroupViewModel : ObservableObject
{
    public string FriendlyName { get; }
    public string ProcessName { get; }
    public ImageSource? Icon { get; }
    public IReadOnlyList<WindowItemViewModel> Windows { get; }

    public int WindowCount => Windows.Count;
    public string WindowCountDisplay => WindowCount == 1 ? "1 window" : $"{WindowCount} windows";
    public bool HasActiveWindow => Windows.Any(w => w.IsActive);

    public ApplicationGroupViewModel(string friendlyName, string processName, ImageSource? icon, IReadOnlyList<WindowItemViewModel> windows)
    {
        FriendlyName = friendlyName;
        ProcessName = processName;
        Icon = icon;
        Windows = windows;
    }
}
