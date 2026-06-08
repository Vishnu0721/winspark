using WinSpark.Domain.Models;

namespace WinSpark.Domain.Interfaces.Engines;

public interface IWindowIntelligenceEngine
{
    Task<WindowIntelligenceResult> AnalyzeWindowAsync(WindowInfo window, CancellationToken cancellationToken = default);
    Task<WindowIntelligenceResult> AnalyzeWindowByHandleAsync(long windowHandle, CancellationToken cancellationToken = default);
}
