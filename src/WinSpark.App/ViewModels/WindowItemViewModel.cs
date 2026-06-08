using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using WinSpark.Domain.Enums;
using WinSpark.Domain.Models;

namespace WinSpark.App.ViewModels;

public partial class WindowItemViewModel : ObservableObject
{
    public long Handle { get; }
    public string Title { get; }
    public string ProcessName { get; }
    public string FriendlyName { get; }
    public int ProcessId { get; }
    public string ExecutablePath { get; }
    public long MemoryBytes { get; }
    public double CpuPercent { get; }
    public DateTime? StartTimeUtc { get; }
    public WindowStateKind WindowState { get; }
    public bool IsActive { get; }
    public ImageSource? Icon { get; }

    public string MemoryDisplay { get; }
    public string CpuDisplay => $"{CpuPercent:F1}%";
    public string StartTimeDisplay => StartTimeUtc?.ToLocalTime().ToString("g") ?? "N/A";
    public string StateDisplay => WindowState.ToString();
    public string ActiveDisplay => IsActive ? "Yes" : "No";

    public WindowItemViewModel(WindowInfo window, ImageSource? icon = null)
    {
        Handle = window.Handle;
        Title = window.Title;
        ProcessName = window.ProcessName;
        FriendlyName = window.FriendlyName;
        ProcessId = window.ProcessId;
        ExecutablePath = window.ExecutablePath;
        MemoryBytes = window.MemoryBytes;
        CpuPercent = window.CpuPercent;
        StartTimeUtc = window.StartTimeUtc;
        WindowState = window.WindowState;
        IsActive = window.IsActive;
        Icon = icon;
        MemoryDisplay = WindowInfo.FormatBytes(window.MemoryBytes);
    }
}
