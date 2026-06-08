using WinSpark.Domain.Models;

namespace WinSpark.Domain.Interfaces.Engines;

public interface IWindowActionService
{
    Task<WindowActionResult> ExecuteAsync(WindowActionRequest request, CancellationToken cancellationToken = default);
    Task<WindowActionResult> BringToFrontAsync(long windowHandle, CancellationToken cancellationToken = default);
    Task<WindowActionResult> ActivateAsync(long windowHandle, CancellationToken cancellationToken = default);
    Task<WindowActionResult> MinimizeAsync(long windowHandle, CancellationToken cancellationToken = default);
    Task<WindowActionResult> MaximizeAsync(long windowHandle, CancellationToken cancellationToken = default);
    Task<WindowActionResult> RestoreAsync(long windowHandle, CancellationToken cancellationToken = default);
    Task<WindowActionResult> CloseAsync(long windowHandle, CancellationToken cancellationToken = default);
    Task<WindowActionResult> MoveAsync(long windowHandle, int x, int y, CancellationToken cancellationToken = default);
    Task<WindowActionResult> ResizeAsync(long windowHandle, int width, int height, CancellationToken cancellationToken = default);
}
