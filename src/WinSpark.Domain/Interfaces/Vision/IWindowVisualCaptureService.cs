using WinSpark.Domain.Models.Vision;

namespace WinSpark.Domain.Interfaces.Vision;

public interface IWindowVisualCaptureService
{
    Task<WindowCapture> CaptureWindowAsync(long windowHandle, CancellationToken cancellationToken = default);
    Task<WindowCapture> CaptureAreaAsync(long windowHandle, WindowCaptureArea area, CancellationToken cancellationToken = default);
    Task<WindowCapture> CaptureRegionAsync(long windowHandle, CaptureRegion region, CancellationToken cancellationToken = default);
    Task<WindowCapture> CaptureScreenRegionAsync(CaptureRegion region, CancellationToken cancellationToken = default);
}
