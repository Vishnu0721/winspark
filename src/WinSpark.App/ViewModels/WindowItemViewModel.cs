using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using WinSpark.Domain.Enums;
using WinSpark.Domain.Models;

namespace WinSpark.App.ViewModels;

public partial class WindowItemViewModel : ObservableObject
{
    public long Handle { get; }

    [ObservableProperty] private string _title;
    [ObservableProperty] private string _displayLabel;
    [ObservableProperty] private string _displayTitle;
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
    public string ActiveDisplay => IsActive ? "Active" : "Running";
    public string ProcessDisplay => string.IsNullOrWhiteSpace(ProcessName) ? "N/A" : ProcessName;
    public string ProcessIdDisplay => ProcessId > 0 ? ProcessId.ToString() : "N/A";
    public string StateSummaryDisplay => $"{ActiveDisplay} ({StateDisplay})";
    public string CpuMemorySummaryDisplay => $"{CpuDisplay} / {MemoryDisplay}";
    public string ExecutableDisplay => string.IsNullOrWhiteSpace(ExecutablePath) ? "N/A" : ExecutablePath;

    public WindowItemViewModel(WindowInfo window, ImageSource? icon, string displayLabel, string displayTitle)
    {
        Handle = window.Handle;
        _title = window.Title;
        _displayLabel = displayLabel;
        _displayTitle = displayTitle;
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

    public void UpdateFrom(WindowInfo window, string displayLabel, string displayTitle)
    {
        Title = window.Title;
        DisplayLabel = displayLabel;
        DisplayTitle = displayTitle;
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
