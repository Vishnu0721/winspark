using System.Diagnostics;
using System.Runtime.InteropServices;
using WinSpark.Domain.Interfaces.Connectors;
using WinSpark.Domain.Interfaces.Vision;
using WinSpark.Domain.Models.Vision;

namespace WinSpark.Infrastructure.Vision;

public sealed class WindowVisualCaptureService : IWindowVisualCaptureService
{
    private readonly IWhatsAppVisualLayoutService _layout;

    public WindowVisualCaptureService(IWhatsAppVisualLayoutService layout)
    {
        _layout = layout;
    }

    public Task<WindowCapture> CaptureWindowAsync(long windowHandle, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (windowHandle <= 0)
            return Task.FromResult(BuildCapture(0, [], WindowCaptureArea.FullWindow, 0, 0, null));

        var (w, h) = WindowCaptureNative.GetWindowSize(windowHandle);
        var bytes = WindowCaptureNative.CaptureWindow(windowHandle);
        return Task.FromResult(BuildCapture(windowHandle, bytes, WindowCaptureArea.FullWindow, w, h, null));
    }

    public Task<WindowCapture> CaptureAreaAsync(long windowHandle, WindowCaptureArea area, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (windowHandle <= 0)
            return Task.FromResult(BuildCapture(0, [], area, 0, 0, null));

        var (w, h) = WindowCaptureNative.GetWindowSize(windowHandle);
        if (w <= 0 || h <= 0)
            return Task.FromResult(BuildCapture(windowHandle, [], area, 0, 0, null));

        var regionName = area switch
        {
            WindowCaptureArea.ChatHeader => "ChatHeader",
            WindowCaptureArea.MessageArea => "MessageArea",
            WindowCaptureArea.InputArea => "ComposeArea",
            WindowCaptureArea.Sidebar => "Sidebar",
            _ => "FullWindow"
        };

        var region = regionName == "FullWindow"
            ? new CaptureRegion { X = 0, Y = 0, Width = w, Height = h }
            : _layout.GetRegion(w, h, regionName);

        var bytes = WindowCaptureNative.CaptureRegion(windowHandle, region);
        if (regionName != "FullWindow")
            _layout.RecordSuccessfulCapture(w, h, regionName);

        return Task.FromResult(BuildCapture(windowHandle, bytes, area, w, h, region));
    }

    public Task<WindowCapture> CaptureRegionAsync(long windowHandle, CaptureRegion region, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (windowHandle <= 0)
            return Task.FromResult(BuildCapture(0, [], WindowCaptureArea.Custom, 0, 0, region));

        var (w, h) = WindowCaptureNative.GetWindowSize(windowHandle);
        var bytes = WindowCaptureNative.CaptureRegion(windowHandle, region);
        return Task.FromResult(BuildCapture(windowHandle, bytes, WindowCaptureArea.Custom, w, h, region));
    }

    public Task<WindowCapture> CaptureScreenRegionAsync(CaptureRegion region, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var bytes = WindowCaptureNative.CaptureScreenRegion(region);
        return Task.FromResult(new WindowCapture
        {
            ImageBytes = bytes,
            CapturedAtUtc = DateTime.UtcNow,
            WindowHandle = 0,
            Region = region,
            Metadata = new WindowCaptureMetadata
            {
                Area = WindowCaptureArea.Custom.ToString(),
                WindowWidth = region.Width,
                WindowHeight = region.Height
            }
        });
    }

    private static WindowCapture BuildCapture(long handle, byte[] bytes, WindowCaptureArea area, int w, int h, CaptureRegion? region) =>
        new()
        {
            ImageBytes = bytes,
            CapturedAtUtc = DateTime.UtcNow,
            WindowHandle = handle,
            Region = region,
            Metadata = new WindowCaptureMetadata
            {
                Area = area.ToString(),
                WindowWidth = w,
                WindowHeight = h,
                ProcessName = TryGetProcessName(handle)
            }
        };

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

    private static string TryGetProcessName(long handle)
    {
        try
        {
            GetWindowThreadProcessId(new IntPtr(handle), out var pid);
            return Process.GetProcessById((int)pid).ProcessName;
        }
        catch
        {
            return string.Empty;
        }
    }
}
