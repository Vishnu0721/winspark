using System.Text;
using WinSpark.Domain.Enums;

namespace WinSpark.Infrastructure.Native;

internal sealed class WindowEnumerator
{
    public IReadOnlyList<NativeWindowDescriptor> EnumerateVisibleWindows()
    {
        var results = new List<NativeWindowDescriptor>();
        NativeMethods.EnumWindows((hWnd, _) =>
        {
            if (!NativeMethods.IsWindowVisible(hWnd))
                return true;

            var titleLength = NativeMethods.GetWindowTextLength(hWnd);
            if (titleLength == 0)
                return true;

            var titleBuilder = new StringBuilder(titleLength + 1);
            _ = NativeMethods.GetWindowText(hWnd, titleBuilder, titleBuilder.Capacity);
            var title = titleBuilder.ToString().Trim();
            if (string.IsNullOrWhiteSpace(title))
                return true;

            NativeMethods.GetWindowThreadProcessId(hWnd, out var processId);
            if (processId == 0)
                return true;

            results.Add(new NativeWindowDescriptor
            {
                Handle = hWnd,
                Title = title,
                ProcessId = (int)processId,
                WindowState = ResolveWindowState(hWnd)
            });

            return true;
        }, IntPtr.Zero);

        return results;
    }

    public IntPtr GetForegroundWindowHandle() => NativeMethods.GetForegroundWindow();

    private static WindowStateKind ResolveWindowState(IntPtr hWnd)
    {
        if (NativeMethods.IsIconic(hWnd))
            return WindowStateKind.Minimized;

        if (NativeMethods.IsZoomed(hWnd))
            return WindowStateKind.Maximized;

        return WindowStateKind.Normal;
    }
}

internal sealed class NativeWindowDescriptor
{
    public IntPtr Handle { get; init; }
    public string Title { get; init; } = string.Empty;
    public int ProcessId { get; init; }
    public WindowStateKind WindowState { get; init; }
}
