using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using WinSpark.Domain.Enums;
using WinSpark.Domain.Models;

namespace WinSpark.App.ViewModels;

public partial class WindowItemViewModel : ObservableObject
{
    public long Handle { get; }

    [ObservableProperty] private string _title;
    [ObservableProperty] private bool _isActive;
    [ObservableProperty] private long _memoryBytes;
    [ObservableProperty] private double _cpuPercent;
    [ObservableProperty] private WindowStateKind _windowState;

    public string ProcessName { get; }
    public string FriendlyName { get; }
    public int ProcessId { get; }
    public string ExecutablePath { get; }
    public DateTime? StartTimeUtc { get; }
    public ImageSource? Icon { get; }

    public string MemoryDisplay => WindowInfo.FormatBytes(MemoryBytes);
    public string CpuDisplay => $"{CpuPercent:F1}%";
    public string StartTimeDisplay => StartTimeUtc?.ToLocalTime().ToString("g") ?? "N/A";
    public string StateDisplay => WindowState.ToString();
    public string ActiveDisplay => IsActive ? "Yes" : "No";

    public WindowItemViewModel(WindowInfo window, ImageSource? icon = null)
    {
        Handle = window.Handle;
        _title = window.Title;
        ProcessName = window.ProcessName;
        FriendlyName = window.FriendlyName;
        ProcessId = window.ProcessId;
        ExecutablePath = window.ExecutablePath;
        _memoryBytes = window.MemoryBytes;
        _cpuPercent = window.CpuPercent;
        StartTimeUtc = window.StartTimeUtc;
        _windowState = window.WindowState;
        _isActive = window.IsActive;
        Icon = icon;
    }

    public void UpdateFrom(WindowInfo window)
    {
        Title = window.Title;
        IsActive = window.IsActive;
        MemoryBytes = window.MemoryBytes;
        CpuPercent = window.CpuPercent;
        WindowState = window.WindowState;
        OnPropertyChanged(nameof(MemoryDisplay));
        OnPropertyChanged(nameof(CpuDisplay));
        OnPropertyChanged(nameof(ActiveDisplay));
        OnPropertyChanged(nameof(StateDisplay));
    }
}
