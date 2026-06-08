using WinSpark.Domain.Enums;
using WinSpark.Domain.Interfaces.Automation;
using WinSpark.Domain.Interfaces.Engines;
using WinSpark.Domain.Models;
using WinSpark.Infrastructure.Native;

namespace WinSpark.Infrastructure.Engines;

public sealed class WindowActionService : IWindowActionService
{
    private readonly IAutomationThreadManager _staManager;

    public WindowActionService(IAutomationThreadManager staManager) => _staManager = staManager;

    public Task<WindowActionResult> ExecuteAsync(WindowActionRequest request, CancellationToken cancellationToken = default)
        => _staManager.InvokeAsync(() => ExecuteInternal(request), cancellationToken);

    public Task<WindowActionResult> BringToFrontAsync(long windowHandle, CancellationToken cancellationToken = default)
        => ExecuteAsync(new WindowActionRequest { WindowHandle = windowHandle, Action = WindowActionKind.BringToFront }, cancellationToken);

    public Task<WindowActionResult> ActivateAsync(long windowHandle, CancellationToken cancellationToken = default)
        => ExecuteAsync(new WindowActionRequest { WindowHandle = windowHandle, Action = WindowActionKind.Activate }, cancellationToken);

    public Task<WindowActionResult> MinimizeAsync(long windowHandle, CancellationToken cancellationToken = default)
        => ExecuteAsync(new WindowActionRequest { WindowHandle = windowHandle, Action = WindowActionKind.Minimize }, cancellationToken);

    public Task<WindowActionResult> MaximizeAsync(long windowHandle, CancellationToken cancellationToken = default)
        => ExecuteAsync(new WindowActionRequest { WindowHandle = windowHandle, Action = WindowActionKind.Maximize }, cancellationToken);

    public Task<WindowActionResult> RestoreAsync(long windowHandle, CancellationToken cancellationToken = default)
        => ExecuteAsync(new WindowActionRequest { WindowHandle = windowHandle, Action = WindowActionKind.Restore }, cancellationToken);

    public Task<WindowActionResult> CloseAsync(long windowHandle, CancellationToken cancellationToken = default)
        => ExecuteAsync(new WindowActionRequest { WindowHandle = windowHandle, Action = WindowActionKind.Close }, cancellationToken);

    public Task<WindowActionResult> MoveAsync(long windowHandle, int x, int y, CancellationToken cancellationToken = default)
        => ExecuteAsync(new WindowActionRequest { WindowHandle = windowHandle, Action = WindowActionKind.Move, X = x, Y = y }, cancellationToken);

    public Task<WindowActionResult> ResizeAsync(long windowHandle, int width, int height, CancellationToken cancellationToken = default)
        => ExecuteAsync(new WindowActionRequest { WindowHandle = windowHandle, Action = WindowActionKind.Resize, Width = width, Height = height }, cancellationToken);

    private static WindowActionResult ExecuteInternal(WindowActionRequest request)
    {
        var handle = new IntPtr(request.WindowHandle);
        if (!WindowActionNativeMethods.IsWindow(handle))
            return WindowActionResult.Failed("Invalid window handle.");

        try
        {
            switch (request.Action)
            {
                case WindowActionKind.BringToFront:
                    WindowActionNativeMethods.BringWindowToTop(handle);
                    WindowActionNativeMethods.SetForegroundWindow(handle);
                    break;
                case WindowActionKind.Activate:
                    WindowActionNativeMethods.SetForegroundWindow(handle);
                    break;
                case WindowActionKind.Minimize:
                    WindowActionNativeMethods.ShowWindow(handle, WindowActionNativeMethods.SW_SHOWMINIMIZED);
                    break;
                case WindowActionKind.Maximize:
                    WindowActionNativeMethods.ShowWindow(handle, WindowActionNativeMethods.SW_SHOWMAXIMIZED);
                    break;
                case WindowActionKind.Restore:
                    WindowActionNativeMethods.ShowWindow(handle, WindowActionNativeMethods.SW_RESTORE);
                    break;
                case WindowActionKind.Close:
                    WindowActionNativeMethods.SendMessage(handle, WindowActionNativeMethods.WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
                    break;
                case WindowActionKind.Move:
                    if (!request.X.HasValue || !request.Y.HasValue)
                        return WindowActionResult.Failed("Move requires X and Y coordinates.");
                    WindowActionNativeMethods.SetWindowPos(handle, WindowActionNativeMethods.HWND_TOP,
                        request.X.Value, request.Y.Value, 0, 0,
                        WindowActionNativeMethods.SWP_NOSIZE | WindowActionNativeMethods.SWP_SHOWWINDOW);
                    break;
                case WindowActionKind.Resize:
                    if (!request.Width.HasValue || !request.Height.HasValue)
                        return WindowActionResult.Failed("Resize requires Width and Height.");
                    NativeMethods.GetWindowRect(handle, out var rect);
                    WindowActionNativeMethods.SetWindowPos(handle, WindowActionNativeMethods.HWND_TOP,
                        rect.Left, rect.Top, request.Width.Value, request.Height.Value,
                        WindowActionNativeMethods.SWP_SHOWWINDOW);
                    break;
                default:
                    return WindowActionResult.Failed($"Unsupported action: {request.Action}");
            }

            return WindowActionResult.Succeeded();
        }
        catch (Exception ex)
        {
            return WindowActionResult.Failed(ex.Message);
        }
    }
}
